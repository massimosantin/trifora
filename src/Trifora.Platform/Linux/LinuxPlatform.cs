using System.Runtime.Versioning;
using Trifora.Platform.Unix;

namespace Trifora.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed class LinuxPlatform : IPlatform
{
    public PlatformKind Kind => PlatformKind.Linux;

    public ShellInfo Shell { get; } = UnixShell.FromEnvironment("/bin/sh");
}
