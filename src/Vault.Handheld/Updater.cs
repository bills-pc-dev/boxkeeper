using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vault.Handheld;

/// <summary>
/// Gets the newest Knulli build from the public GitHub releases over Wi-Fi. The download is unpacked next to the
/// program (ports/Boxkeeper.update) and the launcher swaps it in the next time Vault starts, so nothing in use
/// is replaced while it runs. Saves and the vault (/userdata/Boxkeeper) are never touched.
/// </summary>
internal static class Updater
{
    public static string Repo => Environment.GetEnvironmentVariable("VAULT_UPDATE_REPO") ?? "bills-pc-dev/boxkeeper";
    /// <summary>The Knulli build's name in a release; the old name is still published for installs from before the rename.</summary>
    private static readonly string[] Assets = ["Boxkeeper-handheld.zip", "Boxkeeper-knulli.zip", "Pokemon-Vault-knulli.zip"];

    /// <summary>The build this is (written by make_knulli_port.sh), or "dev".</summary>
    public static string Installed
    {
        get
        {
            try { return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "VERSION")).Trim(); }
            catch (Exception) { return "dev"; }
        }
    }

    public sealed record Release(string Tag, string Build, string ZipUrl);

    private static HttpClient Http() => new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) })
    {
        Timeout = TimeSpan.FromMinutes(5),
        DefaultRequestHeaders = { { "User-Agent", "Boxkeeper-Handheld" }, { "Accept", "application/vnd.github+json" } },
    };

    /// <summary>The newest release with a Knulli zip. Throws with a readable message when offline.</summary>
    public static Release Latest()
    {
        using var http = Http();
        string json;
        try { json = http.GetStringAsync($"{Environment.GetEnvironmentVariable("VAULT_UPDATE_API") ?? "https://api.github.com"}/repos/{Repo}/releases/latest").GetAwaiter().GetResult(); }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        { throw new InvalidOperationException("No release has been published yet."); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        { throw new InvalidOperationException("Couldn't reach GitHub. Is Wi-Fi on?"); }
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var tag = r.GetProperty("tag_name").GetString() ?? "?";
        var body = r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        var build = Regex.Match(body, @"Build ([0-9a-f]{7,40})") is { Success: true } m ? m.Groups[1].Value : tag;
        var assets = r.GetProperty("assets").EnumerateArray().ToList();
        foreach (var want in Assets)
            foreach (var a in assets)
                if (a.GetProperty("name").GetString() == want)
                    return new Release(tag, build, a.GetProperty("browser_download_url").GetString()!);
        throw new InvalidOperationException($"Release {tag} has no Anbernic build.");
    }

    public static bool IsCurrent(Release r) =>
        Installed != "dev" && (r.Build.StartsWith(Installed, StringComparison.OrdinalIgnoreCase) || Installed.StartsWith(r.Build, StringComparison.OrdinalIgnoreCase));

    /// <summary>Downloads and unpacks the release beside the program; it is put in place when Vault next starts.</summary>
    public static void Stage(Release r)
    {
        var ports = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!;
        var dest = Path.Combine(ports, "Boxkeeper.update");
        var tmp = dest + ".part";
        var zip = Path.Combine(ports, "Boxkeeper.update.zip");
        try
        {
            using (var http = Http())
            using (var s = http.GetStreamAsync(r.ZipUrl).GetAwaiter().GetResult())
            using (var f = File.Create(zip))
                s.CopyTo(f);
            if (Directory.Exists(tmp))
                Directory.Delete(tmp, true);
            ZipFile.ExtractToDirectory(zip, tmp);
            if (!File.Exists(Path.Combine(tmp, "Boxkeeper", "Boxkeeper")) && !File.Exists(Path.Combine(tmp, "PokemonVault", "PokemonVaultHandheld")))
                throw new InvalidOperationException("The download doesn't look like a Vault build; nothing was changed.");
            if (Directory.Exists(dest))
                Directory.Delete(dest, true);
            Directory.Move(tmp, dest);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException)
        {
            throw new InvalidOperationException($"Download failed ({e.Message}); nothing was changed.");
        }
        finally
        {
            try { File.Delete(zip); } catch (Exception) { }
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception) { }
        }
    }
}
