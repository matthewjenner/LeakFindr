using System.Runtime.InteropServices;

namespace LeakFindr.Mail.App;

/// <summary>Asks Windows whether this process is in an AppContainer, as the launcher starts it. Nothing else can claim it.</summary>
internal static partial class Sandbox
{
    private const nint OwnToken = -4;
    private const int IsAppContainer = 29;

    public static bool IsOn => GetTokenInformation(OwnToken, IsAppContainer, out int value, sizeof(int), out _) && value != 0;

    [LibraryImport("advapi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(nint token, int kind, out int value, int length, out int returned);
}
