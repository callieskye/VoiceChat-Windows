using System.Net.Http.Json;

namespace VoiceChat;

/// Looks up a player's public avatar picture. No login; only the username is sent, and it isn't kept.
public static class Roblox
{
    public sealed record User(long Id, string Name, string DisplayName);
    private sealed record Users(List<User>? Data);
    private sealed record Thumb(string? State, string? ImageUrl);
    private sealed record Thumbs(List<Thumb>? Data);

    /// The name as read, then spellings with letters that look the same on screen (l I 1, O 0) or a missed underscore.
    public static List<string> Spellings(string name, int limit = 80)
    {
        static string Alike(char c) => c switch { 'l' => "li1", 'i' => "il1", '1' => "1li", 'o' => "o0", '0' => "0o", _ => c.ToString() };
        name = name.ToLowerInvariant();
        var all = new List<string> { name };
        foreach (var start in new[] { name, name.Replace("_", "") }.Distinct())
        {
            List<string> made = [""];
            foreach (char c in start)
            {
                var options = Alike(c);
                // Past the limit, keep the letter as it was read.
                made = made.Count * options.Length > limit ? made.ConvertAll(m => m + c) : made.SelectMany(m => options.Select(o => m + o)).ToList();
            }
            all.AddRange(made);
        }
        return all.Where(s => s.Length is >= 3 and <= 26).Distinct().Take(limit).ToList();
    }

    /// The exact name wins if the display name fits. A changed spelling must match a display name, and be the only one that does.
    public static User? Pick(IReadOnlyCollection<User> users, string? username, string? displayName)
    {
        var exact = username is null ? null : users.FirstOrDefault(u => u.Name.Equals(username, StringComparison.OrdinalIgnoreCase));
        if (exact is not null && (displayName is null || SameName(displayName, exact.DisplayName))) return exact;
        if (displayName is null || !displayName.Any(char.IsAsciiLetter)) return null;
        var fits = users.Where(u => u != exact && u.DisplayName.Any(char.IsAsciiLetter) && SameName(displayName, u.DisplayName)).ToList();
        // An exact display name beats one that's a letter off.
        var same = fits.Where(u => u.DisplayName.Equals(displayName, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.Count == 1 ? same[0] : same.Count == 0 && fits.Count == 1 ? fits[0] : null;
    }

    /// Display names read off the screen can be a letter off, or use symbols that can't be read at all.
    public static bool SameName(string read, string real)
    {
        static string Plain(string s) => s.ToLowerInvariant().Keep(char.IsAsciiLetterOrDigit);
        string a = Plain(read), b = Plain(real);
        return a.Length == 0 || b.Length == 0 || Text.Distance(a, b) <= b.Length / 4;
    }

    private static readonly HttpClient Web = MakeWeb();
    private static HttpClient MakeWeb()
    {
        var web = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        return web;
    }

    /// The picture as a PNG. Null when it isn't certain whose it is, or Roblox has none.
    public static async Task<byte[]?> Avatar(RecordPage page)
    {
        var names = page.Username is { } sure ? [sure] : page.Guesses;
        if (names.Count == 0) return null;
        using var reply = await Web.PostAsJsonAsync("https://users.roblox.com/v1/usernames/users",
            new { usernames = names.SelectMany(n => Spellings(n, 80 / names.Count)).Distinct().ToList(), excludeBannedUsers = false });
        if (!reply.IsSuccessStatusCode || Pick((await reply.Content.ReadFromJsonAsync<Users>())?.Data ?? [], page.Username, page.DisplayName) is not { } user) return null;
        for (int i = 0; i < 5; i++)
        {
            if (i > 0) await Task.Delay(1000);               // Roblox is still drawing it
            var found = (await Web.GetFromJsonAsync<Thumbs>($"https://thumbnails.roblox.com/v1/users/avatar?userIds={user.Id}&size=720x720&format=Png&isCircular=false"))?.Data?.FirstOrDefault();
            if (found?.State == "Completed" && Uri.TryCreate(found.ImageUrl, UriKind.Absolute, out var link) && link.Scheme == "https" && link.Host.EndsWith(".rbxcdn.com", StringComparison.Ordinal))
                return await Web.GetByteArrayAsync(link);
            if (found?.State is not "Pending") return null;
        }
        return null;
    }
}
