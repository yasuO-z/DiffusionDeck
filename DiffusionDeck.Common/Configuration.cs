using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiffusionDeck.Common
{
    public class Configuration<T>
    {
        private readonly string _settingsPath;
        public bool Portable { get; }

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            WriteIndented = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };

        public Configuration(string settingsPath, bool portable)
        {
            _settingsPath = settingsPath;
            Portable = portable;
        }

        public bool Exists()
        {
            return File.Exists(_settingsPath);
        }

        public bool TryLoad(out T? obj)
        {
            try
            {
                if (File.Exists(_settingsPath))
                {
                    var json = File.ReadAllText(_settingsPath);
                    obj = JsonSerializer.Deserialize<T>(json, _jsonOptions);
                    return true;
                }

                obj = default;

                return false;
            }
            catch (Exception)
            {
                obj = default;

                return false;
            }
        }


        public void Load(out T? obj)
        {
            var json = File.ReadAllText(_settingsPath);

            obj = JsonSerializer.Deserialize<T>(json, _jsonOptions);
        }

        public void Save(T obj)
        {
            var path = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(path) && !Directory.Exists(path)) Directory.CreateDirectory(path);

            var json = JsonSerializer.Serialize(obj, _jsonOptions);

            File.WriteAllText(_settingsPath, json);
        }
    }
}