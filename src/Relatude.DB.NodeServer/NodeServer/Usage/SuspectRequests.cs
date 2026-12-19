namespace Relatude.DB.NodeServer.Usage;

/// <summary>
/// Requests that look like attacks, sorted by their address alone, and counted with the heartbeat's usage: probes for
/// software a site on Relatude.DB does not run, requests for secrets (configuration, keys, version control, backups and
/// the database's own folders), and addresses carrying traversal or injection. A request for a secret answered with
/// content is a leak (<see cref="IsLeak"/>), which <see cref="UsageMeter"/> also writes to the critical error log.
/// Nothing is refused: this only counts.
/// </summary>
public static class SuspectRequests {
    public const string Probe = "probe", Secret = "secret", Injection = "injection";

    /// <summary>A kind of secret: its name, as counted and said, and whether a path asks for it.</summary>
    sealed record SecretRule(string Name, Func<string, bool> Asks);

    // segments and endings no site of pages answers with content; matched on the path in lower case
    static readonly SecretRule[] _secrets = [
        new("env", p => segmentStarts(p, ".env")),
        new("git", p => p.Contains("/.git/") || p.EndsWith("/.git") || p.Contains("/.gitconfig") || p.Contains("/.git-credentials")),
        new("vcs", p => p.Contains("/.svn/") || p.Contains("/.hg/") || p.EndsWith("/.svn") || p.EndsWith("/.hg")),
        new("keys", p => p.Contains("/.aws/") || p.Contains("/.ssh/") || p.Contains("/.docker/") || p.Contains("/.kube/") || p.EndsWith("/.npmrc")
            || p.EndsWith("/.htpasswd") || p.Contains("id_rsa") || p.Contains("id_ed25519") || endsWithAny(p, ".pem", ".key", ".pfx", ".p12")),
        new("config", p => p.EndsWith("/web.config") || p.EndsWith("/secrets.json") || p.EndsWith("/relatude.db.json")
            || p.EndsWith("/docker-compose.yml") || p.EndsWith("/docker-compose.yaml") || p.EndsWith("/.htaccess")
            || (p.Contains("/appsettings") && p.EndsWith(".json"))),
        new("dump", p => endsWithAny(p, ".sql", ".sql.gz", ".sql.zip", ".bak", ".backup", ".dump", ".sqlite", ".sqlite3", ".mdb", ".mdf")),
        new("data", p => p.Contains("/relatude.data/") || p.Contains("/relatude.settings/") || p.Contains("/relatude.data.temp/")),
    ];

    static readonly string[] _probeStarts = [
        "/wp-", "/wordpress", "/phpmyadmin", "/pma/", "/myadmin/", "/cgi-bin", "/vendor/phpunit", "/autodiscover", "/actuator",
        "/owa/", "/ecp/", "/boaform", "/hnap1", "/solr/", "/telescope", "/_ignition", "/server-status", "/administrator/",
        "/joomla", "/drupal", "/magento", "/jenkins", "/manager/html", "/console/", "/hudson", "/geoserver", "/remote/login",
    ];
    // a site on Relatude.DB runs none of these
    static readonly string[] _probeEndings = [".php", ".php7", ".phtml", ".asp", ".jsp", ".jspa", ".cgi", ".do", ".action"];

    static readonly string[] _injection = [
        "../", "..\\", "<script", "javascript:", "${jndi:", "${env:", "union select", "union all select", "' or '1'='1", "\" or \"1\"=\"1",
        " or 1=1", "' or 1=1", "sleep(", "benchmark(", "waitfor delay", "/etc/passwd", "/etc/shadow", "win.ini", "boot.ini", "cmd.exe",
        "/bin/sh", ";wget ", "|wget ", ";curl ", "|curl ", "$(wget", "$(curl", "`wget", "{{7*7}}", "${7*7}", "<?php", "%00", "\0",
        "onerror=", "onload=", "alert(", "document.cookie", "information_schema", "xp_cmdshell",
    ];

    /// <summary>What a request is by its address: <see cref="Probe"/>, <see cref="Secret"/> (with the kind of secret),
    /// <see cref="Injection"/>, or null. <paramref name="rawTarget"/> is the request line's target as sent, path and query,
    /// before the server took dot segments out; without it the path and <paramref name="query"/> are looked at.</summary>
    public static (string? Kind, string? Secret) Classify(string? path, string? rawTarget, string? query) {
        if (string.IsNullOrEmpty(path)) return (null, null);
        var p = path.ToLowerInvariant();
        foreach (var rule in _secrets) if (rule.Asks(p)) return (Secret, rule.Name);
        if (hasInjection(rawTarget ?? path + query)) return (Injection, null);
        foreach (var start in _probeStarts) if (p.StartsWith(start, StringComparison.Ordinal)) return (Probe, null);
        foreach (var end in _probeEndings) if (p.EndsWith(end, StringComparison.Ordinal)) return (Probe, null);
        if (p.Contains("/xmlrpc.php") || p.Contains("wlwmanifest.xml")) return (Probe, null);
        return (null, null);
    }

    /// <summary>A request for a secret answered with content: 2xx, a body of some bytes, and not a page (a site that
    /// answers every address with its single page app's HTML shows no file).</summary>
    public static bool IsLeak(string? kind, int status, long bytes, string? contentType) =>
        kind == Secret && status is >= 200 and < 300 && bytes > 0
        && contentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true;

    static bool hasInjection(string? text) {
        if (string.IsNullOrEmpty(text)) return false;
        // decoded twice at most: scanners encode once or twice to get past filters
        var t = text;
        for (var i = 0; i < 2 && (t.Contains('%') || t.Contains('+')); i++) {
            try { t = Uri.UnescapeDataString(t.Replace('+', ' ')); } catch { break; }
        }
        t = t.ToLowerInvariant();
        foreach (var marker in _injection) if (t.Contains(marker, StringComparison.Ordinal)) return true;
        return false;
    }

    static bool segmentStarts(string path, string start) {
        var at = 0;
        while ((at = path.IndexOf('/' + start, at, StringComparison.Ordinal)) >= 0) {
            var next = at + 1 + start.Length;
            // ".env", ".env.local", ".env.production", not ".environment"
            if (next == path.Length || path[next] is '.' or '/' or '_' or '-') return true;
            at = next;
        }
        return false;
    }

    static bool endsWithAny(string path, params string[] endings) {
        foreach (var end in endings) if (path.EndsWith(end, StringComparison.Ordinal)) return true;
        return false;
    }
}
