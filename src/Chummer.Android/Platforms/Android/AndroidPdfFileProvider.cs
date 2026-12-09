using Android.OS;
using Android.Runtime;

namespace Chummer.Android.Platform;

[Register("com.myexternalbrain.chummer.CharacterPdfFileProvider")]
public sealed class AndroidPdfFileProvider : AndroidX.Core.Content.FileProvider
{
    // Even a mistakenly broadened future intent cannot obtain a writable handle.
    public override ParcelFileDescriptor? OpenFile(global::Android.Net.Uri uri, string mode)
    {
        if (mode != "r") throw new Java.Lang.SecurityException("PDF shares are read-only.");
        return base.OpenFile(uri, mode);
    }

    public override int Delete(global::Android.Net.Uri uri, string? selection, string[]? selectionArgs)
        => throw new Java.Lang.SecurityException("PDF shares cannot be deleted by recipients.");
}
