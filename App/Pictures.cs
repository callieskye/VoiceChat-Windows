using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiceChat;

/// The cars' and suspects' pictures, saved in Pictures\VoiceChat Suspects.
internal static class Pictures
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "VoiceChat Suspects");
    private static readonly Dictionary<string, (DateTime Made, BitmapSource? Image)> Kept = [];

    /// Where it was saved, or null when that didn't work.
    public static string? Save(Picture p, string name, bool seeThrough = false)
    {
        var path = Path.Combine(Folder, name + ".png");
        try
        {
            Directory.CreateDirectory(Folder);
            // The fourth byte means nothing in pictures of the screen.
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(p.W, p.H, 96, 96, seeThrough ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, p.Bytes, p.W * 4)) } };
            using var file = File.Create(path);
            png.Save(file);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// The suspect's picture from Roblox. Null when it wasn't found or there's no internet.
    public static async Task<string?> SaveAvatar(RecordPage page, string name)
    {
        try
        {
            if (await Roblox.Avatar(page) is not { } png) return null;
            var all = new FormatConvertedBitmap(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
            var bytes = new byte[all.PixelWidth * all.PixelHeight * 4];
            all.CopyPixels(bytes, all.PixelWidth * 4, 0);
            return Save(Records.Trimmed(new Picture(all.PixelWidth, all.PixelHeight, bytes)), name, seeThrough: true);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or NotSupportedException or FileFormatException) { return null; }
    }

    /// Null when the file is gone or broken.
    public static BitmapSource? Load(string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        var made = File.GetLastWriteTimeUtc(path);
        if (Kept.TryGetValue(path, out var old) && old.Made == made) return old.Image;
        BitmapSource? image = null;
        try
        {
            using var file = File.OpenRead(path);            // read it all now, so the file can be replaced later
            image = BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException) { }
        if (Kept.Count >= 60) Kept.Clear();
        Kept[path] = (made, image);
        return image;
    }
}
