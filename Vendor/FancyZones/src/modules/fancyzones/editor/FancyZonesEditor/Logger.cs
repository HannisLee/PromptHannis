using System;
using System.Diagnostics;

namespace ManagedCommon;

internal static class Logger
{
    internal static void LogInfo(string message) => Trace.WriteLine(message);
    internal static void LogError(string message, Exception error = null) => Trace.TraceError($"{message} {error}");
    internal static void LogTrace([System.Runtime.CompilerServices.CallerMemberName] string member = "") => Trace.WriteLine(member);
}
