using System.Reflection;
using Spherewright.Plugin.Game;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Spherewright.Plugin.Hosting;

/// <summary>Inspect loaded assemblies, never a DLL found by name on disk.</summary>
internal static class NativeCompatibility
{
    internal static void CheckTrialDependencies()
    {
        // These are needed before checkpoint initialization and before a
        // recovery credential can be consumed. Do not invoke a native API here.
        RequireMethod(typeof(GameSave), "SavePath", true, typeof(string), typeof(string));
        RequireMethod(typeof(GameSave), "SaveCurrentGame", true, typeof(bool), typeof(string));
        RequireMethod(typeof(GameSave), "ReadHeader", true, typeof(void), typeof(string),
            typeof(bool), typeof(GameSaveHeader).MakeByRefType());
        RequireMethod(typeof(DSPGame), "StartGame", true, typeof(void), typeof(string));
        RequireMethod(typeof(JToken), "ToString", false, typeof(string), typeof(Formatting), typeof(JsonConverter[]));
    }

    internal static void RequireMethod(Type type, string name, bool isStatic, Type result, params Type[] arguments)
    {
        var flags = BindingFlags.Public | BindingFlags.ExactBinding
            | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
        var method = type.GetMethod(name, flags, null, arguments, null);
        if (method is null || method.ReturnType != result)
            throw new MissingMethodException(type.FullName, name);
    }

    internal static bool IsLinkageFailure(Exception error) =>
        error.GetBaseException() is MissingMemberException or TypeLoadException or FileLoadException
            or BadImageFormatException or DllNotFoundException or EntryPointNotFoundException;

    internal static string DescribeFailure(Exception error)
    {
        var cause = error.GetBaseException();
        // File load exceptions may contain absolute paths. Keep those local.
        var detail = cause is MissingMemberException or TypeLoadException ? cause.Message : cause.GetType().Name;
        return "Required DSP or Plugin dependency unavailable. " + detail;
    }
}
