using System.Diagnostics;

namespace Spherewright.Bridge.Core.Safety;

public static class ActionStartDiagnostics
{
    // Do not expose native exception text, stack traces, paths or user-provided identifiers.
    public static string Site(Exception error, Type owner)
    {
        try
        {
            var trace = new StackTrace(error, false);
            for (var i = 0; i < Math.Min(trace.FrameCount, 32); i++)
            {
                var frame = trace.GetFrame(i);
                var method = frame?.GetMethod();
                if (method is null || method.DeclaringType != owner || method.Name.Length is < 1 or > 80
                    || !method.Name.All(c => char.IsLetterOrDigit(c) || c == '_')) continue;
                var offset = frame!.GetILOffset();
                return offset < 0 ? method.Name : $"{method.Name}+{offset:X}";
            }
        }
        catch (Exception) { /* Stripped Mono metadata. Never replace the original failure. */ }
        return "native_call";
    }

    public static string Reason(Exception error) => error switch
    {
        MissingMemberException or TypeLoadException or FileLoadException => "A required runtime interface is missing or incompatible.",
        IndexOutOfRangeException or ArgumentOutOfRangeException => "A native index or argument was out of range.",
        NullReferenceException => "A required native object was unavailable.",
        InvalidOperationException => "The current game state rejected this operation.",
        IOException or UnauthorizedAccessException => "Required local data could not be accessed.",
        ArithmeticException => "A numeric result could not be verified.",
        ArgumentException => "A native argument was rejected.",
        _ => "The native operation failed unexpectedly.",
    };

    public static string Describe(Exception error, Type owner)
    {
        // Reflection wrappers are common on version-specific calls. Attribute
        // the throw to our caller, but classify the actual underlying failure.
        var site = Site(error, owner);
        var cause = error;
        for (var depth = 0; depth < 4 && cause.InnerException is { } inner
            && cause is System.Reflection.TargetInvocationException or TypeInitializationException; depth++)
            cause = inner;
        var name = cause.GetType().Name;
        return $"{site} ({name.Substring(0, Math.Min(64, name.Length))}). {Reason(cause)}";
    }
}
