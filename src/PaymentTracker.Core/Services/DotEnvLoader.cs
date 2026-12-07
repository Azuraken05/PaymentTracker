namespace PaymentTracker.Core.Services;

public static class DotEnvLoader
{
    private static bool _loaded;

    public static void LoadFromAppOrRepoRoot()
    {
        if (_loaded) return;
        _loaded = true;

        var candidates = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
        foreach (var start in candidates)
        {
            var dir = new DirectoryInfo(start);
            for (var depth = 0; depth < 7 && dir is not null; depth++, dir = dir.Parent)
            {
                var envPath = Path.Combine(dir.FullName, ".env");
                if (!File.Exists(envPath)) continue;
                ParseAndSet(envPath);
                return;
            }
        }
    }

    public static string Get(string key, string fallback = "") =>
        Environment.GetEnvironmentVariable(key) ?? fallback;

    private static void ParseAndSet(string path)
    {
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();
            if (val.Length >= 2 && ((val.StartsWith('"') && val.EndsWith('"')) || (val.StartsWith('\'') && val.EndsWith('\''))))
            {
                val = val[1..^1];
            }
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
            {
                Environment.SetEnvironmentVariable(key, val);
            }
        }
    }
}
