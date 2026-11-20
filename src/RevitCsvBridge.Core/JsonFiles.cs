using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RevitCsvBridge.Core
{
    internal static class JsonFiles
    {
        private static JsonSerializerSettings Settings => new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.None,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            MissingMemberHandling = MissingMemberHandling.Error,
            DateParseHandling = DateParseHandling.None,
            MaxDepth = 96,
            Formatting = Formatting.Indented
        };
        internal static string Write(object value) => JsonConvert.SerializeObject(value, Settings);
        internal static T Read<T>(string path, long maxBytes, params string[] required) =>
            Read<T>(path, maxBytes, null, required);

        internal static T Read<T>(string path, long maxBytes, Action<JObject> validateJson, params string[] required)
        {
            var info = new FileInfo(path);
            Validation.Require(info.Exists, "No se encontró el archivo JSON: " + path);
            Validation.Require(info.Length <= maxBytes, "El archivo JSON supera el tamaño permitido.");
            using (var stream = new StreamReader(path, new System.Text.UTF8Encoding(false, true), true))
                return Read<T>(stream, validateJson, required);
        }

        internal static T Read<T>(TextReader stream, Action<JObject> validateJson, params string[] required)
        {
            try
            {
                using (var reader = new JsonTextReader(stream) { MaxDepth = 96, DateParseHandling = DateParseHandling.None })
                {
                    var json = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    Validation.Require(!reader.Read(), "El JSON contiene datos adicionales.");
                    foreach (var key in required) Validation.Require(json.Property(key, StringComparison.Ordinal) != null, "Falta el campo JSON obligatorio: " + key);
                    validateJson?.Invoke(json);
                    return json.ToObject<T>(JsonSerializer.Create(Settings));
                }
            }
            catch (JsonException ex) { throw new FormatException("JSON no válido: " + ex.Message, ex); }
        }
        internal static void AtomicWrite(string path, string text)
        {
            string full = Path.GetFullPath(path);
            string temp = full + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, text, new System.Text.UTF8Encoding(false));
                if (File.Exists(full)) File.Replace(temp, full, null);
                else File.Move(temp, full);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
