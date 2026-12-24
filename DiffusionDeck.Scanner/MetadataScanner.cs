using DiffusionDeck.Common;
using System.Threading;
using DiffusionDeck.ComfyUI;

namespace DiffusionDeck.IO
{
    public static class MetadataScanner
    {
        private static HashSet<string> ParseExtensions(string extensions)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(extensions))
            {
                return result;
            }

            foreach (var raw in extensions.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (raw.Length == 0) continue;
                var normalized = raw.StartsWith('.') ? raw : "." + raw;
                result.Add(normalized);
            }

            return result;
        }

        private static IEnumerable<string> EnumerateFilesSinglePass(
            string path,
            HashSet<string> allowedExtensions,
            HashSet<string> excludePaths,
            bool recursive,
            CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            if (!excludePaths.Contains(path))
            {
                IEnumerable<string> dirFiles;
                try
                {
                    dirFiles = Directory.EnumerateFiles(path, "*", new EnumerationOptions
                    {
                        IgnoreInaccessible = true
                    });
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
                {
                    Logger.Log($"MetadataScanner.EnumerateFilesSinglePass: {ex}");
                    yield break;
                }

                foreach (var file in dirFiles)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        yield break;
                    }

                    var ext = Path.GetExtension(file);
                    if (!string.IsNullOrEmpty(ext) && allowedExtensions.Contains(ext))
                    {
                        yield return file;
                    }
                }
            }

            if (recursive && !cancellationToken.IsCancellationRequested)
            {
                IEnumerable<string> dirs;
                try
                {
                    dirs = Directory.GetDirectories(path);
                }
                catch (UnauthorizedAccessException)
                {
                    yield break;
                }
                catch (System.Security.SecurityException)
                {
                    yield break;
                }

                foreach (var dir in dirs)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        yield break;
                    }

                    foreach (var file in EnumerateFilesSinglePass(dir, allowedExtensions, excludePaths, recursive, cancellationToken))
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            yield break;
                        }
                        yield return file;
                    }
                }
            }
        }

        public static IEnumerable<string> GetFiles(string path, string extensions, bool recursive, HashSet<string> excludePaths, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested || !Directory.Exists(path))
            {
                return [];
            }

            var allowedExtensions = ParseExtensions(extensions);
            if (allowedExtensions.Count == 0)
            {
                return [];
            }

            return EnumerateFilesSinglePass(path, allowedExtensions, excludePaths, recursive, cancellationToken);
        }


        public static IEnumerable<string> EnumerateFiles(string path, string extension, HashSet<string> excludePaths, bool recursive, CancellationToken cancellationToken)
        {
            if (!excludePaths.Contains(path))
            {
                var dirFiles = Directory.EnumerateFiles(path, $"*{extension}", new EnumerationOptions()
                {
                    IgnoreInaccessible = true,
                    MatchCasing = MatchCasing.CaseInsensitive
                });

                foreach (var file in dirFiles)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    yield return file;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    yield break;
                }
            }

            if (recursive)
            {
                IEnumerable<string> dirs = [];

                try
                {
                    dirs = Directory.GetDirectories(path);
                }
                catch (System.UnauthorizedAccessException)
                {
                    yield break;
                }
                catch (System.Security.SecurityException)
                {
                    yield break;
                }

                foreach (var dir in dirs)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    var childDirFiles = EnumerateFiles(dir, extension, excludePaths, recursive, cancellationToken);

                    foreach (var file in childDirFiles)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            break;
                        }
                        yield return file;
                    }
                }
            }
        }

        public static IEnumerable<string> GetFiles(string path, string extensions, HashSet<string>? ignoreFiles, bool recursive, HashSet<string> excludePaths, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested || !Directory.Exists(path))
            {
                return [];
            }

            var allowedExtensions = ParseExtensions(extensions);
            if (allowedExtensions.Count == 0)
            {
                return [];
            }

            var files = EnumerateFilesSinglePass(path, allowedExtensions, excludePaths, recursive, cancellationToken);
            if (ignoreFiles != null)
            {
                files = files.Where(f => !ignoreFiles.Contains(f));
            }

            return files;
        }



        public static IEnumerable<FileParameters> Scan(IEnumerable<string> files, ComfyUIParser parser)
        {
            foreach (var file in files)
            {
                FileParameters? fp = Metadata.ReadFromFile(file, parser);

                if (fp != null)
                {
                    yield return fp;
                }
            }
        }


    }
}
