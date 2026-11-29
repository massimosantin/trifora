using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>
/// Recognises by name files that probably hold passwords, keys or tokens, so
/// that the panels can show them in their own colour.
/// </summary>
/// <remarks>The name part of Bifora's <c>Secrets.swift</c>; looking inside files comes with wave 3.</remarks>
public static class SecretNames
{
    /// <summary>Names that are examples, not secrets.</summary>
    private static readonly string[] Examples = ["example", "sample", "template", "dist", "defaults"];

    /// <summary>The kind of secret a file name stands for; null for an ordinary name.</summary>
    public static string? Kind(string name)
    {
        var lower = name.ToLowerInvariant();
        var ext = Path.GetExtension(lower).TrimStart('.');
        if (lower == ".env" || lower.StartsWith(".env.", StringComparison.Ordinal) || lower.EndsWith(".env", StringComparison.Ordinal))
        {
            var suffix = lower.Split('.')[^1];
            return Examples.Contains(suffix) ? null : L("variabili d'ambiente");
        }
        if (lower is "id_rsa" or "id_dsa" or "id_ecdsa" or "id_ed25519" or "id_ecdsa_sk" or "id_ed25519_sk")
        {
            return L("chiave privata SSH");
        }
        // Not .key (Keynote uses it) nor .asc and .gpg (public keys, encrypted data).
        if (ext is "pem" or "p12" or "pfx" or "p8" or "keystore" or "jks" or "ppk" or "kdbx")
        {
            return ext == "kdbx" ? L("archivio di password") : L("chiave o certificato");
        }
        if (lower is ".npmrc" or ".pypirc" or ".netrc" or ".git-credentials" or ".htpasswd" or ".pgpass" or "credentials"
            or "credentials.json" or "secrets.json" or "secrets.yml" or "secrets.yaml" or "secrets.toml" or ".dockercfg" or "auth.json")
        {
            return L("credenziali");
        }
        if (lower.StartsWith("service-account", StringComparison.Ordinal) && ext == "json")
        {
            return L("chiave di un account di servizio");
        }
        return ext is "secret" or "secrets" ? L("segreti") : null;
    }

    public static bool IsSecret(string name) => Kind(name) is not null;
}
