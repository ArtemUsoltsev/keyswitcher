using System.Runtime.CompilerServices;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Tests;

internal static class TestSetup
{
    /// <summary>Тести не пишуть у справжній журнал користувача (%APPDATA%\KeySwitcher\log.txt).</summary>
    [ModuleInitializer]
    internal static void Init() => Log.Disabled = true;
}
