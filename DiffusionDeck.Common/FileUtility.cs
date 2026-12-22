using System;
using System.IO;

namespace DiffusionDeck.Common;

public static class FileUtility
{
    private static readonly string[] ReservedNames = ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "..", "."];

    public static (double ScaledSize, string FormattedSize) ToIECPrefix(long size)
    {
        double fsize = size;

        var ssize = $"{fsize:n} B";

        if (fsize >= 1073741824)
        {
            fsize /= 1073741824;
            ssize = $"{fsize:n2} GiB";
        }
        else if (fsize >= 1048576)
        {
            fsize /= 1048576;
            ssize = $"{fsize:n2} MiB";
        }
        else if (fsize >= 1024)
        {
            fsize /= 1024;
            ssize = $"{fsize:n2} KiB";
        }

        return (fsize, ssize);
    }


    public static bool IsValidFilename(string filename)
    {
        if (Array.IndexOf(ReservedNames, filename.ToUpperInvariant()) != -1)
        {
            return false;
        }

        char[] invalidChars = Path.GetInvalidFileNameChars();

        if (filename.IndexOfAny(invalidChars) != -1)
        {
            return false;
        }

        if (filename.Trim() != filename)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(filename))
        {
            return false;
        }

        return true;
    }
}