using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

// On Win10 a display change in a child may evict the parent's current-resolution
// cache entry. Keep that entry readable while the shell updates the shared cache.
// Never write any image, change the theme, or hold a handle during normal use.
internal static class Wallpaper
{
    public static void PreserveForTransition()
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Themes\CachedFiles");
        foreach (var screen in Screen.AllScreens)
        {
            string pattern = "CachedImage_" + screen.Bounds.Width + "_" + screen.Bounds.Height + "_POS*.jpg";
            try
            {
                foreach (string path in Directory.GetFiles(folder, pattern))
                {
                    var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    Task.Delay(8000).ContinueWith(delegate(Task ignored) { file.Dispose(); }, TaskScheduler.Default);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
