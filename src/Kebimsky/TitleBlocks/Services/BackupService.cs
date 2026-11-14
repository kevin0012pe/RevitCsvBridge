using System;
using System.IO;
using System.Runtime.Serialization.Json;
using Kebimsky.TitleBlocks.Models;

namespace Kebimsky.TitleBlocks.Services;

public sealed class BackupService
{
    private readonly string? _directory;

    public BackupService(string? directory = null)
    {
        _directory = directory;
    }

    public string Save(TitleBlockSnapshot snapshot, long targetTypeId, string targetFamily, string targetType)
    {
        var directory = _directory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localData))
                throw new IOException("No se pudo localizar la carpeta de datos locales para el respaldo.");
            directory = Path.Combine(localData, "Kebimsky", "Membretes", "Respaldos");
        }
        directory = Path.GetFullPath(directory!);
        Directory.CreateDirectory(directory);
        var created = DateTime.UtcNow;
        var filename = $"membrete_{created:yyyyMMdd'T'HHmmssfffffff'Z'}_{Guid.NewGuid():N}.json";
        var path = Path.Combine(directory, filename);
        var payload = new BackupEnvelope
        {
            Format = "Kebimsky.titleblock.backup.v1",
            CreatedUtc = created.ToString("O"),
            Scope = new[] { "Conjunto", "Datos" },
            Target = new BackupTarget { TypeId = targetTypeId, Family = targetFamily, Type = targetType },
            Snapshot = snapshot
        };
        var serializer = new DataContractJsonSerializer(typeof(BackupEnvelope),
            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            serializer.WriteObject(file, payload);
            file.Flush(true);
        }
        return path;
    }
}

public sealed class BackupEnvelope
{
    public string Format { get; set; } = string.Empty;
    public string CreatedUtc { get; set; } = string.Empty;
    public string[] Scope { get; set; } = Array.Empty<string>();
    public BackupTarget Target { get; set; } = new();
    public TitleBlockSnapshot Snapshot { get; set; } = new();
}

public sealed class BackupTarget
{
    public long TypeId { get; set; }
    public string Family { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
}
