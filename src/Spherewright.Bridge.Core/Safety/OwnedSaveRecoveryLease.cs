using System.Diagnostics;
using System.Security.Cryptography;

namespace Spherewright.Bridge.Core.Safety;

/// <summary>A caller-selected fixed-slot file is held read-only through native asynchronous loading.</summary>
public sealed class OwnedSaveRecoveryLease : IDisposable
{
    private const int MiB = 1024 * 1024;
    public const long MaximumFileBytes = 256L * MiB;

    // Keep small-file verification bounded as before. Allow up to four seconds
    // per file for larger worlds, including the last read and hash finalization.
    internal static TimeSpan VerificationBudget(long length) =>
        TimeSpan.FromSeconds(2 + Math.Max(0, Math.Min(MaximumFileBytes, length) - 64L * MiB) / (96d * MiB));

    private static void CheckBudget(Stopwatch timer, TimeSpan budget)
    {
        if (timer.Elapsed > budget)
            throw OwnedSavePrefixReader.Unsupported("Save verification timed out after the 2–4 second file-size budget. No unverified file can be used.");
    }
    private readonly FileStream _stream;
    private readonly string _protectedIdentity;

    private OwnedSaveRecoveryLease(FileStream stream, OwnedSavePrefixEvidence prefix,
        DateTimeOffset writtenAtUtc, string contentHash, string protectedIdentity)
    {
        _stream = stream;
        _protectedIdentity = protectedIdentity;
        Prefix = prefix;
        WrittenAtUtc = writtenAtUtc;
        ContentFingerprint = "sha256:" + contentHash.ToLowerInvariant();
        Fingerprint = CanonicalStateHash.Combine("verified-owned-last-exit-v1", prefix.FileLength,
            prefix.GameTick, prefix.SavedAtUtc, prefix.GameVersion, prefix.Peaceful, prefix.Sandbox,
            prefix.MatchesExpectedIdentity, prefix.PrefixEnd, writtenAtUtc, contentHash);
    }

    public OwnedSavePrefixEvidence Prefix { get; }
    public DateTimeOffset WrittenAtUtc { get; }
    public string Fingerprint { get; }
    public string ContentFingerprint { get; }

    // Do not expose either name or the world's seed. These are the immutable
    // creation time/version and galaxy descriptor fields from researched
    // GameDesc v10/v11, not a claim about loaded gameplay or the old action.
    public bool IsBoundToIdentity(string expectedIdentity) =>
        string.Equals(_protectedIdentity, expectedIdentity, StringComparison.Ordinal);

    // Compares a loaded native name to the leased file without disclosing it.
    public bool MatchesEmbeddedIdentity(string? actualIdentity) => !string.IsNullOrWhiteSpace(actualIdentity)
        && Prefix.EmbeddedIdentityFingerprint == CanonicalStateHash.Combine("native-save-embedded-identity-v1", actualIdentity);

    public bool HasNativeWorldIdentity() => Prefix.DescriptorVersion is 10 or 11 && ReadNativeWorldIdentity() is not null;

    public bool HasSameNativeWorldIdentity(OwnedSaveRecoveryLease other)
    {
        if (other is null || Prefix.GameVersion != other.Prefix.GameVersion
            || Prefix.DescriptorVersion is not (10 or 11) || other.Prefix.DescriptorVersion != Prefix.DescriptorVersion) return false;
        var left = ReadNativeWorldIdentity(); var right = other.ReadNativeWorldIdentity();
        return left is not null && right is not null && left.SequenceEqual(right);
    }

    // GameDesc 10 and 11 share the audited fixed world-identity prefix, but a
    // cross-version comparison is allowed only for the one explicitly bound
    // 29151→29659 trial migration. Same-version callers keep the stricter method above.
    public bool HasSameNativeWorldIdentityForTrialMigration(OwnedSaveRecoveryLease other)
    {
        if (other is null) return false;
        var target = Prefix.GameVersion == OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion ? this
            : other.Prefix.GameVersion == OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion ? other : null;
        var source = ReferenceEquals(target, this) ? other : ReferenceEquals(target, other) ? this : null;
        if (target is null || source is null
            || !OwnedWorldVersionCompatibilityPolicy.IsTrialPrimaryMigration(source.Prefix.GameVersion, target.Prefix.GameVersion)
            || source.Prefix.DescriptorVersion != 10 || target.Prefix.DescriptorVersion != 11
            || !target.Prefix.Trial
            || !source.Prefix.MatchesExpectedIdentity || !target.Prefix.MatchesExpectedIdentity)
            return false;

        var sourceIdentity = source.ReadNativeWorldIdentity();
        var targetIdentity = target.ReadNativeWorldIdentity();
        return sourceIdentity is not null && targetIdentity is not null
            && sourceIdentity.SequenceEqual(targetIdentity);
    }

    private byte[]? ReadNativeWorldIdentity()
    {
        // GameDesc.Export v10 and v11 have the same fixed prefix from
        // creation ticks through playerProto. New environment flags follow it.
        const int identityBytes = 44;
        var position = _stream.Position;
        try
        {
            if (Prefix.PrefixEnd < 0 || _stream.Length - Prefix.PrefixEnd < identityBytes) return null;
            _stream.Position = Prefix.PrefixEnd;
            using var reader = new BinaryReader(_stream, System.Text.Encoding.UTF8, leaveOpen: true);
            var value = reader.ReadBytes(identityBytes);
            if (value.Length != identityBytes) return null;
            var creationTicks = BitConverter.ToInt64(value, 0);
            var starCount = BitConverter.ToInt32(value, 32);
            return creationTicks > 0 && creationTicks <= DateTime.MaxValue.Ticks && starCount > 0 ? value : null;
        }
        finally { _stream.Position = position; }
    }

    public static OwnedSaveRecoveryLease Open(string fixedSlotPath, string protectedIdentity,
        GameVersionAdmission? admission = null) => Open(fixedSlotPath, protectedIdentity, admission, false);

    public static OwnedSaveRecoveryLease Open(string fixedSlotPath, string protectedIdentity,
        GameVersionAdmission? admission, bool allowTrialMigrationSource) =>
        OpenCore(fixedSlotPath, protectedIdentity, allowRenamedIdentity: false, admission, allowTrialMigrationSource);

    // This is only a file reader, not a source selector or authorization.
    // The caller must independently bind a fixed LastExit, original world
    // descriptor, exact current tick and separately observed fingerprint.
    public static OwnedSaveRecoveryLease OpenForRenamedLastExit(string fixedSlotPath, string protectedIdentity, GameVersionAdmission? admission = null)
    {
        if ((File.GetAttributes(fixedSlotPath) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The fixed LastExit must be a regular file.");
        return OpenCore(fixedSlotPath, protectedIdentity, allowRenamedIdentity: true, admission, allowTrialMigrationSource: false);
    }

    private static OwnedSaveRecoveryLease OpenCore(string fixedSlotPath, string protectedIdentity, bool allowRenamedIdentity,
        GameVersionAdmission? admission, bool allowTrialMigrationSource)
    {
        if (admission?.IsTrial == true && (File.GetAttributes(fixedSlotPath) & FileAttributes.ReparsePoint) != 0)
            throw OwnedSavePrefixReader.Unsupported("A trial requires a regular save file.");
        var stream = new FileStream(fixedSlotPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length > MaximumFileBytes)
                throw OwnedSavePrefixReader.Unsupported($"Save exceeds the {MaximumFileBytes / MiB} MiB verification limit. Use a supported smaller copy.");
            var budget = VerificationBudget(stream.Length);
            var timer = Stopwatch.StartNew();
            var prefix = OwnedSavePrefixReader.Read(stream, protectedIdentity, admission, allowTrialMigrationSource);
            if (!prefix.EmbeddedIdentityPresent || !prefix.MatchesExpectedIdentity && !allowRenamedIdentity)
                throw OwnedSavePrefixReader.Unsupported("The fixed slot does not match the exact protected identity.");
            var writtenAt = new DateTimeOffset(File.GetLastWriteTimeUtc(fixedSlotPath), TimeSpan.Zero);
            stream.Position = 0;
            var buffer = new byte[65536];
            using (var hash = SHA256.Create())
            {
                int count;
                long total = 0;
                while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
                {
                    total += count;
                    if (total > MaximumFileBytes)
                        throw OwnedSavePrefixReader.Unsupported("Save grew beyond the 256 MiB verification limit.");
                    CheckBudget(timer, budget);
                    hash.TransformBlock(buffer, 0, count, buffer, 0);
                }
                hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                CheckBudget(timer, budget);
                if (total != prefix.FileLength || stream.Length != prefix.FileLength
                    || File.GetLastWriteTimeUtc(fixedSlotPath) != writtenAt.UtcDateTime)
                    throw OwnedSavePrefixReader.Unsupported("The recovery file changed during verification.");
                return new OwnedSaveRecoveryLease(stream, prefix, writtenAt,
                    BitConverter.ToString(hash.Hash!).Replace("-", string.Empty), protectedIdentity);
            }
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public void Dispose() => _stream.Dispose();
}
