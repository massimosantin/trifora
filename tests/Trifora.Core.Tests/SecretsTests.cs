namespace Trifora.Core.Tests;

/// <summary>Bifora's SecretsTests.swift.</summary>
[Collection(nameof(SharedLanguage))]
public class SecretsTests
{
    [Fact]
    public void Knows_secret_names()
    {
        foreach (var name in new[] { ".env", ".env.local", ".env.production", "prod.env", "id_ed25519", "server.pem", "cert.p12",
                     "AuthKey_ABC.p8", ".npmrc", ".netrc", "credentials", "service-account-prod.json", "vault.kdbx" })
        {
            Assert.True(SecretNames.Kind(name) is not null, name);
        }
        foreach (var name in new[] { ".env.example", ".env.sample", ".env.template", "id_ed25519.pub", "main.swift", "README.md",
                     "environment.ts", "keys.txt", "credentials.md", "Talk.key", "pubkey.asc" })
        {
            Assert.True(SecretNames.Kind(name) is null, name);
        }
    }

    [Fact]
    public void Finds_secrets_in_text()
    {
        Assert.Equal("chiave privata", Secrets.KindOfContent("-----BEGIN OPENSSH PRIVATE KEY-----\nabc"));
        Assert.Equal("chiave di accesso AWS", Secrets.KindOfContent("aws_access_key_id = AKIAIOSFODNN7EXAMPLE"));
        Assert.Equal("token di GitHub", Secrets.KindOfContent("token: ghp_" + new string('a', 36)));
        Assert.Equal("chiave di Anthropic", Secrets.KindOfContent("ANTHROPIC_API_KEY=sk-ant-api03-" + new string('x', 40)));
        Assert.Equal("chiave di OpenAI", Secrets.KindOfContent("key = 'sk-proj-" + string.Concat(Enumerable.Repeat("Ab1", 15)) + "'"));
        Assert.Equal("token di Slack", Secrets.KindOfContent("xoxb-1234567890-abcdefghij"));
        Assert.Equal("chiave delle API di Google", Secrets.KindOfContent("AIza" + new string('B', 35)));
        Assert.Equal("chiave di Stripe", Secrets.KindOfContent("sk_live_" + new string('9', 24)));
        Assert.Null(Secrets.KindOfContent("let skip = 1 // nothing to see, sk-short"));
        Assert.Null(Secrets.KindOfContent("-----BEGIN PUBLIC KEY-----"));
    }

    [Fact]
    public void Scans_files_and_folders()
    {
        using var box = new Sandbox();
        box.File("app/.env", "TOKEN=1");
        box.File("app/.env.example", "TOKEN=");
        box.File("app/src/config.swift", "let key = \"AKIAIOSFODNN7EXAMPLE\"");
        box.File("app/src/main.swift", "print(1)");
        box.File("app/node_modules/x/.env", "TOKEN=2");
        box.File("app/.git/config", "-----BEGIN RSA PRIVATE KEY-----");
        box.File("app/big.txt", new string('A', Secrets.ContentLimit + 10));
        var app = box.PathOf("app");
        var found = Secrets.Scan([app], cancel: TestContext.Current.CancellationToken).Select(f => Path.GetRelativePath(app, f.Path).Replace('\\', '/')).Order(StringComparer.Ordinal);
        Assert.Equal([".env", "src/config.swift"], found);
        Assert.Equal(new SecretReason(true, "variabili d'ambiente"), Secrets.Check(box.PathOf("app/.env")));
        Assert.Equal(new SecretReason(false, "chiave di accesso AWS"), Secrets.Check(box.PathOf("app/src/config.swift")));
        Assert.Null(Secrets.Check(box.PathOf("app/src/config.swift"), readingContent: false));
        Assert.Empty(Secrets.Scan([box.PathOf("app/src/main.swift")], cancel: TestContext.Current.CancellationToken));
    }
}
