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
                    var options = new JsonSerializerOptions
                    {
                        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
                    };
                    obj = JsonSerializer.Deserialize<T>(json, options);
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

            var options = new JsonSerializerOptions
            {
                NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
            };

            obj = JsonSerializer.Deserialize<T>(json, options);
        }

        public void Save(T obj)
        {
            var path = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(path) && !Directory.Exists(path)) Directory.CreateDirectory(path);

            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
            };


            var json = JsonSerializer.Serialize(obj, options);

            File.WriteAllText(_settingsPath, json);
        }
    }
}