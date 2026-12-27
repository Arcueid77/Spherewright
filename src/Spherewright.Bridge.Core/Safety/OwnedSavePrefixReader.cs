using System.Globalization;
using System.Text;

namespace Spherewright.Bridge.Core.Safety;

/// <summary>
/// Reads only the researched DSP v7 or v8 / GameData v13 identity prefix. Never imports a world,
/// reads account values or screenshots, or returns the embedded save name.
/// The caller supplies the protected identity, not a filename prefix.
/// </summary>
public static class OwnedSavePrefixReader
{
    public const int MaximumScreenshotBytes = 16 * 1024 * 1024;
    public const int MaximumAccountNameBytes = 4096;
    public const int MaximumIdentityBytes = 1024;

    // Expose only bounded parser diagnostics. Other exceptions can include a
    // private path, account, ticket or save name.
    private static readonly object PublicReason = new object();

    internal static InvalidDataException Unsupported(string reason)
    {
        var error = new InvalidDataException(reason);
        error.Data[PublicReason] = reason;
        return error;
    }

    public static string FailureReason(Exception error) =>
        error.Data[PublicReason] as string ?? (error is EndOfStreamException ? "Truncated DSP save prefix." : error.GetType().Name);

    public static OwnedSavePrefixEvidence Read(Stream stream, string expectedOwnedIdentity,
        GameVersionAdmission? admission = null) => Read(stream, expectedOwnedIdentity, admission, false);

    public static OwnedSavePrefixEvidence Read(Stream stream, string expectedOwnedIdentity,
        GameVersionAdmission? admission, bool allowTrialMigrationSource)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead || !stream.CanSeek || stream.Position != 0)
            throw new ArgumentException("A readable, seekable save prefix at offset zero is required.", nameof(stream));
        if (string.IsNullOrWhiteSpace(expectedOwnedIdentity)
            || Encoding.UTF8.GetByteCount(expectedOwnedIdentity) > MaximumIdentityBytes)
            throw new ArgumentException("A bounded protected identity is required.", nameof(expectedOwnedIdentity));

        using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true), leaveOpen: true))
        {
            if (!reader.ReadBytes(6).SequenceEqual(Encoding.ASCII.GetBytes("VFSAVE")))
                throw Unsupported("The native save signature is invalid.");
            var fileLength = reader.ReadInt64();
            if (fileLength != stream.Length || fileLength < 52)
                throw Unsupported("The native save length does not match the complete file.");
            var header = reader.ReadInt32();
            var trial = admission?.IsTrial == true;
            if (header != 7 && !(trial && header == 8))
                throw Unsupported($"Unsupported DSP save header {header}. Trial approval cannot change the parser.");
            var sandbox = ReadBoolean(reader);
            var peaceful = ReadBoolean(reader);
            // Native GameSave writes isEnvDamageMode after peace in v8.
            // It is independent of peaceful mode and never supplies proof of it.
            if (header == 8) ReadBoolean(reader);
            var version = new int[4];
            for (var i = 0; i < version.Length; i++)
            {
                version[i] = reader.ReadInt32();
                if (version[i] < 0) throw Unsupported("Negative game version component.");
            }
            var gameTick = reader.ReadInt64();
            var savedAtTicks = reader.ReadInt64();
            if (gameTick < 0 || savedAtTicks < DateTime.MinValue.Ticks || savedAtTicks > DateTime.MaxValue.Ticks)
                throw Unsupported("Invalid save time evidence.");

            var screenshotBytes = reader.ReadInt32();
            if (screenshotBytes < 0 || screenshotBytes > MaximumScreenshotBytes)
                throw Unsupported("The screenshot exceeds the bounded prefix layout.");
            Skip(reader, screenshotBytes);
            SkipAccount(reader);
            Skip(reader, sizeof(ulong)); // Cluster generation, not ownership evidence.
            var dataVersion = reader.ReadInt32();
            var patchVersion = reader.ReadInt32();
            if (dataVersion != 13)
                throw Unsupported($"Unsupported DSP GameData prefix {dataVersion}. Expected 13.");
            SkipAccount(reader);
            var identityBytes = ReadStringByteLength(reader, MaximumIdentityBytes);
            var bytes = reader.ReadBytes(identityBytes);
            if (bytes.Length != identityBytes) throw new EndOfStreamException();
            var identity = new UTF8Encoding(false, true).GetString(bytes);
            var descriptorVersion = reader.ReadInt32();
            var gameVersion = string.Join(".", version.Select(value => value.ToString(CultureInfo.InvariantCulture)));
            // The build must match separately from the exact layout tuple.
            // A trial reads a prior build only as an explicitly requested, exact migration source.
            var exactTrialMigrationSource = trial && allowTrialMigrationSource
                && OwnedWorldVersionCompatibilityPolicy.IsTrialPrimaryMigration(gameVersion, admission!.GameVersion);
            if (admission is { Allowed: false }
                || trial && admission!.GameVersion != gameVersion && !exactTrialMigrationSource)
                throw Unsupported($"The DSP save version {gameVersion} does not match the admitted runtime. Trial migration is unavailable.");
            var legacy = !trial && gameVersion == OwnedWorldVersionCompatibilityPolicy.SourceVersion
                && patchVersion == 22 && descriptorVersion == 9;
            var genericTrialLayout = trial && admission!.GameVersion != OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion;
            var current = header == 7 && (genericTrialLayout
                    || !trial && OwnedWorldVersionCompatibilityPolicy.IsResearchedTarget(gameVersion)
                    || exactTrialMigrationSource)
                && patchVersion == 23 && descriptorVersion == 10;
            var environment = trial && admission!.GameVersion == gameVersion
                && header == 8 && patchVersion == 23 && descriptorVersion == 11;
            if (!legacy && !current && !environment)
                throw Unsupported($"Unsupported DSP save layout for {gameVersion} (header {header}, GameData {dataVersion}, patch {patchVersion}, GameDesc {descriptorVersion}).");
            return new OwnedSavePrefixEvidence(
                fileLength, gameTick, new DateTimeOffset(savedAtTicks, TimeSpan.Zero),
                gameVersion,
                peaceful, sandbox, string.Equals(identity, expectedOwnedIdentity, StringComparison.Ordinal),
                stream.Position, CanonicalStateHash.Combine("native-save-embedded-identity-v1", identity),
                !string.IsNullOrWhiteSpace(identity), descriptorVersion, trial);
        }
    }

    private static bool ReadBoolean(BinaryReader reader)
    {
        var value = reader.ReadByte();
        if (value > 1) throw Unsupported("Noncanonical native Boolean.");
        return value == 1;
    }

    private static void SkipAccount(BinaryReader reader)
    {
        if (reader.ReadInt32() != 0) throw Unsupported("Unsupported account prefix layout.");
        Skip(reader, sizeof(int) + sizeof(ulong));
        Skip(reader, ReadStringByteLength(reader, MaximumAccountNameBytes));
    }

    private static int ReadStringByteLength(BinaryReader reader, int maximum)
    {
        uint length = 0;
        for (var index = 0; index < 5; index++)
        {
            var value = reader.ReadByte();
            if (index == 4 && (value & 0xf0) != 0)
                throw Unsupported("Invalid native string length.");
            length |= (uint)(value & 0x7f) << (index * 7);
            if ((value & 0x80) != 0) continue;
            if (index > 0 && value == 0)
                throw Unsupported("Noncanonical native string length.");
            if (length > maximum || length > reader.BaseStream.Length - reader.BaseStream.Position)
                throw Unsupported("A native string exceeds the bounded prefix.");
            return (int)length;
        }
        throw Unsupported("Invalid native string length.");
    }

    private static void Skip(BinaryReader reader, int count)
    {
        if (count < 0 || count > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new EndOfStreamException();
        reader.BaseStream.Seek(count, SeekOrigin.Current);
    }
}

public sealed class OwnedSavePrefixEvidence
{
    internal OwnedSavePrefixEvidence(long fileLength, long gameTick, DateTimeOffset savedAtUtc,
        string gameVersion, bool peaceful, bool sandbox, bool matchesExpectedIdentity, long prefixEnd,
        string embeddedIdentityFingerprint, bool embeddedIdentityPresent, int descriptorVersion, bool trial)
    {
        FileLength = fileLength;
        GameTick = gameTick;
        SavedAtUtc = savedAtUtc;
        GameVersion = gameVersion;
        Peaceful = peaceful;
        Sandbox = sandbox;
        MatchesExpectedIdentity = matchesExpectedIdentity;
        PrefixEnd = prefixEnd;
        EmbeddedIdentityFingerprint = embeddedIdentityFingerprint;
        EmbeddedIdentityPresent = embeddedIdentityPresent;
        DescriptorVersion = descriptorVersion;
        Trial = trial;
    }

    public long FileLength { get; }
    public long GameTick { get; }
    public DateTimeOffset SavedAtUtc { get; }
    public string GameVersion { get; }
    public bool Peaceful { get; }
    public bool Sandbox { get; }
    public bool MatchesExpectedIdentity { get; }
    public long PrefixEnd { get; }
    internal int DescriptorVersion { get; }
    internal bool Trial { get; }
    internal string EmbeddedIdentityFingerprint { get; }
    internal bool EmbeddedIdentityPresent { get; }
}
