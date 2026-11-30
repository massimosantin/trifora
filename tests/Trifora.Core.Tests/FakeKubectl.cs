using Trifora.Core;

namespace Trifora.TestSupport;

/// <summary>
/// A <c>kubectl</c> for the tests, written as a shell script: the pod is this
/// computer, so <c>exec … -- command</c> runs the command here, on the files
/// of the test. It knows two contexts (<c>dev</c>, current, and <c>prod-eu</c>),
/// the pods <c>shop/web</c> (containers <c>app</c> and <c>sidecar</c>) and
/// <c>default/job-1</c> (Succeeded); a pod called <c>sleepy</c> is Pending.
/// ConfigMaps and Secrets come from <see cref="Json"/>, a log is a few lines.
/// Every call is written to <see cref="Log"/>. Not on Windows, which has no <c>sh</c>.
/// </summary>
internal sealed class FakeKubectl : IDisposable
{
    private const string Script = """
        #!/bin/sh
        printf '%s\n' "$*" >> "$TRIFORA_FAKE_LOG"
        mode=
        for a in "$@"; do
          case "$a" in
            exec|get|config|logs|port-forward|diff|apply|kustomize) mode=$a; break;;
          esac
        done
        case "$mode" in
          exec)
            while [ "$1" != "--" ]; do shift; done
            shift
            exec "$@";;
          config)
            case "$*" in
              *get-contexts*) printf 'dev\nprod-eu\n';;
              *current-context*) echo dev;;
            esac;;
          get)
            case "$*" in
              *configmaps,secrets*) cat "$TRIFORA_FAKE_JSON";;
              *"get pods"*) printf 'shop       web      Running    app,sidecar\ndefault    job-1    Succeeded  run\n';;
              *"get pod sleepy"*) printf Pending;;
              *"get pod "*) printf Running;;
            esac;;
          logs)
            printf 'first line\nsecond line\n';;
          kustomize)
            printf 'kind: ConfigMap\n';;
          diff)
            echo "+  replicas: 3"; exit 1;;
          apply)
            echo "configmap/web configured";;
          port-forward)
            echo "Forwarding from 127.0.0.1:18080 -> 80"
            exec sleep 600;;
        esac
        exit 0
        """;

    public FakeKubectl()
    {
        Folder = Directory.CreateTempSubdirectory("TriforaKubectl-").FullName;
        Tool = Path.Combine(Folder, "kubectl");
        Log = Path.Combine(Folder, "calls.log");
        Json = Path.Combine(Folder, "config.json");
        File.WriteAllText(Tool, Script.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");
        File.WriteAllText(Log, "");
        File.WriteAllText(Json, """{"items": []}""");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(Tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public string Folder { get; }
    public string Tool { get; }
    public string Log { get; }
    public string Json { get; }

    /// <summary>What kubectl gets: where to write its calls and read the ConfigMaps (and no login shell read).</summary>
    public IReadOnlyDictionary<string, string> Environment => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["TRIFORA_FAKE_LOG"] = Log,
        ["TRIFORA_FAKE_JSON"] = Json,
    };

    /// <summary>The calls made so far, one line each.</summary>
    public IReadOnlyList<string> Calls => File.ReadAllLines(Log);

    public static bool IsAvailable => !OperatingSystem.IsWindows();

    public void Dispose()
    {
        try
        {
            FileOperation.DeleteItem(Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
