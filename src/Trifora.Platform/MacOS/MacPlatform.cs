using System.Runtime.Versioning;
using Trifora.Platform.Unix;

namespace Trifora.Platform.MacOS;

[SupportedOSPlatform("macos")]
internal sealed class MacPlatform : IPlatform
{
    public PlatformKind Kind => PlatformKind.MacOS;

    public ShellInfo Shell { get; } = UnixShell.FromEnvironment("/bin/zsh");
}
