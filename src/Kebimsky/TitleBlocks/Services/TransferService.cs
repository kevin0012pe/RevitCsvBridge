using Kebimsky.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Kebimsky.TitleBlocks.Models;

namespace Kebimsky.TitleBlocks.Services;

/// <summary>
/// Transfers only Yes/No instance parameters in Conjunto and Datos. All methods
/// must execute synchronously in an authorized Revit API context.
/// </summary>
public sealed class TransferService
{
    private const double GeometryTolerance = 1e-7;

    public static bool IsTitleBlock(Element? element)
    {
        return element is FamilyInstance && element.IsValidObject
            && element.Category != null && ElementIds.GetValue(element.Category.Id) == (long)BuiltInCategory.OST_TitleBlocks;
    }

    public TitleBlockSnapshot Capture(Document document, FamilyInstance source)
    {
        if (document is null || document.IsFamilyDocument || document.IsReadOnly)
            throw new TransferException("Abre un proyecto editable de Revit.");
        if (!IsTitleBlock(source) || !source.Document.Equals(document))
            throw new TransferException("Selecciona un solo cuadro de rotulación del proyecto.");
        if (!source.GroupId.Equals(ElementId.InvalidElementId))
            throw new TransferException("El membrete pertenece a un grupo. Esta versión no edita grupos.");
        if (document.GetElement(source.OwnerViewId) is not ViewSheet sheet)
            throw new TransferException("El membrete no está colocado en un plano.");

        var rows = new List<ParameterSnapshot>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Conjunto"] = 0,
            ["Datos"] = 0
        };
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (Parameter parameter in source.Parameters)
        {
            var group = GetSupportedGroup(parameter);
            if (group is null) continue;
            if (parameter.StorageType != StorageType.Integer
                || !parameter.Definition.GetDataType().Equals(SpecTypeId.Boolean.YesNo))
                throw new TransferException($"Esta versión admite casillas Sí/No. Revisa: {parameter.Definition.Name}.");
            if (!parameter.HasValue)
                throw new TransferException($"La casilla no tiene valor: {parameter.Definition.Name}.");

            var (kind, identity) = GetIdentity(parameter);
            if (!identities.Add(kind + "\0" + identity))
                throw new TransferException($"Parámetro de origen ambiguo: {parameter.Definition.Name}.");
            var value = parameter.AsInteger();
            if (value != 0 && value != 1)
                throw new TransferException($"La casilla tiene un valor no válido: {parameter.Definition.Name}.");
            rows.Add(new ParameterSnapshot
            {
                Name = parameter.Definition.Name,
                Group = group,
                Kind = kind,
                Identity = identity,
                Spec = parameter.Definition.GetDataType().TypeId,
                Value = value
            });
            counts[group]++;
        }
        if (rows.Count == 0)
            throw new TransferException("El membrete no tiene casillas en Conjunto o Datos.");

        var symbol = source.Symbol;
        return new TitleBlockSnapshot
        {
            SourceId = ElementIds.GetValue(source.Id),
            SourceUniqueId = source.UniqueId,
            SourceTypeId = ElementIds.GetValue(source.GetTypeId()),
            OwnerViewId = ElementIds.GetValue(source.OwnerViewId),
            SourceFamily = symbol.FamilyName,
            SourceType = symbol.Name,
            SheetNumber = sheet.SheetNumber,
            SheetName = sheet.Name,
            ProjectTitle = document.Title,
            ProjectPath = document.PathName,
            Location = CaptureLocation(source),
            Pinned = source.Pinned,
            Parameters = rows.OrderBy(row => row.Group, StringComparer.Ordinal)
                .ThenBy(row => row.Name, StringComparer.Ordinal).ToList(),
            Counts = counts
        };
    }

    /// <summary>
    /// Preserves the captured values or rolls back the complete transaction
    /// group, including a failure detected after the inner transaction commits.
    /// </summary>
    public TransferResult Transfer(Document document, long sourceId, long targetTypeId, TitleBlockSnapshot snapshot)
    {
        if (document is null || document.IsFamilyDocument || document.IsReadOnly || document.IsModifiable)
            throw new TransferException("El proyecto debe ser editable y no tener otra transacción abierta.");
        if (snapshot is null)
            throw new TransferException("No hay un respaldo válido del membrete.");
        if (document.GetElement(ElementIds.FromValue(sourceId)) is not FamilyInstance source
            || !IsTitleBlock(source) || ElementIds.GetValue(source.Id) != snapshot.SourceId
            || !string.Equals(source.UniqueId, snapshot.SourceUniqueId, StringComparison.Ordinal))
            throw new TransferException("El respaldo no corresponde al membrete seleccionado.");
        if (!SnapshotsMatch(Capture(document, source), snapshot))
            throw new TransferException("El membrete cambió después del respaldo. Ejecuta de nuevo el comando.");
        if (targetTypeId == snapshot.SourceTypeId)
            throw new TransferException("Elige un tipo diferente del actual.");
        if (document.GetElement(ElementIds.FromValue(targetTypeId)) is not FamilySymbol target
            || (target.Category == null || ElementIds.GetValue(target.Category.Id) != (long)BuiltInCategory.OST_TitleBlocks))
            throw new TransferException("El destino no es un tipo de cuadro de rotulación.");
        if (!source.IsValidType(target.Id))
            throw new TransferException("Revit no permite ese tipo para el membrete seleccionado.");

        using var group = new TransactionGroup(document, "Cambiar membrete: Conjunto y Datos");
        using var transaction = new Transaction(document, "Restaurar casillas del membrete");
        var failures = new RollbackOnFailure();
        var changedId = sourceId;
        try
        {
            if (group.Start() != TransactionStatus.Started)
                throw new TransferException("No se pudo iniciar el grupo de transacciones.");
            if (transaction.Start() != TransactionStatus.Started)
                throw new TransferException("No se pudo iniciar la transacción.");
            var options = transaction.GetFailureHandlingOptions();
            options.SetFailuresPreprocessor(failures);
            options.SetClearAfterRollback(true);
            options.SetForcedModalHandling(true);
            transaction.SetFailureHandlingOptions(options);

            if (!target.IsActive) target.Activate();
            var replacementId = source.ChangeTypeId(target.Id);
            if (!replacementId.Equals(ElementId.InvalidElementId)) changedId = ElementIds.GetValue(replacementId);
            document.Regenerate();
            if (document.GetElement(ElementIds.FromValue(changedId)) is not FamilyInstance changed || !IsTitleBlock(changed))
                throw new TransferException("No se encontró el membrete después del cambio.");

            // FamilySymbol only exposes type parameters: resolve instance fields
            // after changing the type, while the whole operation is reversible.
            var pairs = snapshot.Parameters.Select(row => (Row: row, Parameter: FindParameter(changed, row))).ToList();
            foreach (var pair in pairs)
            {
                var parameter = pair.Parameter;
                if (parameter.HasValue && parameter.AsInteger() == pair.Row.Value) continue;
                if (parameter.IsReadOnly)
                    throw new TransferException($"El destino es de solo lectura: {pair.Row.Name}.");
                if (!parameter.Set(pair.Row.Value))
                    throw new TransferException($"Revit rechazó el valor de: {pair.Row.Name}.");
            }
            document.Regenerate();
            Verify(document.GetElement(ElementIds.FromValue(changedId)), snapshot, targetTypeId);
            if (transaction.Commit() != TransactionStatus.Committed)
                throw new TransferException("Revit revirtió la transacción. " + string.Join("; ", failures.Messages));

            // Updaters can change values at Commit. Verify again before finishing
            // the outer group, which remains able to undo the committed work.
            Verify(document.GetElement(ElementIds.FromValue(changedId)), snapshot, targetTypeId);
            var result = new TransferResult
            {
                ElementId = changedId,
                TargetTypeId = targetTypeId,
                Total = snapshot.Parameters.Count,
                Counts = new Dictionary<string, int>(snapshot.Counts, StringComparer.Ordinal),
                Verified = true
            };
            if (group.Assimilate() != TransactionStatus.Committed)
                throw new TransferException("No se pudo finalizar el cambio de membrete.");
            return result;
        }
        catch (Exception error)
        {
            var rollbackErrors = new List<string>();
            try
            {
                if (transaction.GetStatus() == TransactionStatus.Started
                    && transaction.RollBack() != TransactionStatus.RolledBack)
                    rollbackErrors.Add("La transacción no confirmó su reversión.");
                else if (transaction.GetStatus() == TransactionStatus.Pending)
                    rollbackErrors.Add("Revit mantiene una resolución de fallos pendiente.");
            }
            catch (Exception rollbackError)
            {
                rollbackErrors.Add(rollbackError.Message);
            }
            try
            {
                if (group.GetStatus() == TransactionStatus.Started
                    && group.RollBack() != TransactionStatus.RolledBack)
                    rollbackErrors.Add("El grupo no confirmó su reversión.");
            }
            catch (Exception rollbackError)
            {
                rollbackErrors.Add(rollbackError.Message);
            }
            if (rollbackErrors.Count > 0)
                throw new TransferException(error.Message + "\nRevisa el estado de Revit: "
                    + string.Join("; ", rollbackErrors), error);
            if (error is TransferException) throw;
            throw new TransferException(error.Message, error);
        }
    }

    private static string? GetSupportedGroup(Parameter parameter)
    {
        // In the Spanish UI Conjunto is PG_COUPLER_ARRAY, not PG_CONSTRUCTION.
        var group = parameter.Definition.GetGroupTypeId();
        if (group.Equals(GroupTypeId.CouplerArray)) return "Conjunto";
        if (group.Equals(GroupTypeId.Data)) return "Datos";
        return null;
    }

    private static (string Kind, string Identity) GetIdentity(Parameter parameter)
    {
        if (parameter.IsShared) return ("guid", parameter.GUID.ToString("D"));
        if (ElementIds.GetValue(parameter.Id) < 0)
            return ("builtin", ElementIds.GetValue(parameter.Id).ToString(CultureInfo.InvariantCulture));
        return ("name", parameter.Definition.Name);
    }

    private static Parameter FindParameter(FamilyInstance element, ParameterSnapshot row)
    {
        var candidates = new List<Parameter>();
        foreach (Parameter parameter in element.Parameters)
        {
            var match = row.Kind switch
            {
                "guid" => parameter.IsShared
                    && string.Equals(parameter.GUID.ToString("D"), row.Identity, StringComparison.OrdinalIgnoreCase),
                "builtin" => string.Equals(ElementIds.GetValue(parameter.Id).ToString(CultureInfo.InvariantCulture),
                    row.Identity, StringComparison.Ordinal),
                "name" => string.Equals(parameter.Definition.Name, row.Name, StringComparison.Ordinal),
                _ => false
            };
            if (match) candidates.Add(parameter);
        }
        if (candidates.Count == 0)
            throw new TransferException($"Falta el parámetro requerido: {row.Name}.");
        if (candidates.Count != 1)
            throw new TransferException($"Nombre o identidad ambiguos: {row.Name}.");
        var found = candidates[0];
        if (GetSupportedGroup(found) is null)
            throw new TransferException($"El parámetro destino está fuera de Conjunto y Datos: {row.Name}.");
        if (found.StorageType != StorageType.Integer
            || !string.Equals(found.Definition.GetDataType().TypeId, row.Spec, StringComparison.Ordinal))
            throw new TransferException($"Tipo de dato incompatible: {row.Name}.");
        return found;
    }

    private static LocationSnapshot? CaptureLocation(Element element)
    {
        if (element.Location is not LocationPoint location) return null;
        return new LocationSnapshot
        {
            X = location.Point.X, Y = location.Point.Y, Z = location.Point.Z,
            Rotation = location.Rotation
        };
    }

    private static void Verify(Element? element, TitleBlockSnapshot snapshot, long expectedTypeId)
    {
        if (element is not FamilyInstance instance || !IsTitleBlock(instance))
            throw new TransferException("El membrete ya no es válido.");
        if (ElementIds.GetValue(instance.GetTypeId()) != expectedTypeId)
            throw new TransferException("El tipo final no coincide con el destino elegido.");
        if (ElementIds.GetValue(instance.OwnerViewId) != snapshot.OwnerViewId)
            throw new TransferException("El membrete cambió de plano.");
        if (instance.Pinned != snapshot.Pinned)
            throw new TransferException("Cambió el estado de anclaje del membrete.");
        var after = CaptureLocation(instance);
        if (!LocationsMatch(snapshot.Location, after))
            throw new TransferException("Cambió la posición o la rotación del membrete.");
        foreach (var row in snapshot.Parameters)
        {
            var parameter = FindParameter(instance, row);
            if (!parameter.HasValue || parameter.AsInteger() != row.Value)
                throw new TransferException($"No se conservó el valor de: {row.Name}.");
        }
    }

    private static bool LocationsMatch(LocationSnapshot? before, LocationSnapshot? after)
    {
        if (before is null || after is null) return before is null && after is null;
        if (Math.Abs(before.X - after.X) > GeometryTolerance
            || Math.Abs(before.Y - after.Y) > GeometryTolerance
            || Math.Abs(before.Z - after.Z) > GeometryTolerance) return false;
        var angle = Math.Abs(before.Rotation - after.Rotation) % (2.0 * Math.PI);
        return Math.Min(angle, 2.0 * Math.PI - angle) <= GeometryTolerance;
    }

    private static bool SnapshotsMatch(TitleBlockSnapshot current, TitleBlockSnapshot saved)
    {
        if (current.SchemaVersion != saved.SchemaVersion || current.SourceId != saved.SourceId
            || current.SourceUniqueId != saved.SourceUniqueId || current.SourceTypeId != saved.SourceTypeId
            || current.OwnerViewId != saved.OwnerViewId || current.SourceFamily != saved.SourceFamily
            || current.SourceType != saved.SourceType || current.SheetNumber != saved.SheetNumber
            || current.SheetName != saved.SheetName || current.ProjectTitle != saved.ProjectTitle
            || current.ProjectPath != saved.ProjectPath || current.Pinned != saved.Pinned
            || !LocationsMatch(current.Location, saved.Location)
            || saved.Parameters is null || current.Parameters.Count != saved.Parameters.Count
            || saved.Counts is null || current.Counts.Count != saved.Counts.Count) return false;
        if (current.Counts.Any(pair => !saved.Counts.TryGetValue(pair.Key, out var count) || count != pair.Value))
            return false;
        for (var index = 0; index < current.Parameters.Count; index++)
        {
            var a = current.Parameters[index];
            var b = saved.Parameters[index];
            if (b is null || a.Name != b.Name || a.Group != b.Group || a.Kind != b.Kind
                || a.Identity != b.Identity || a.Spec != b.Spec || a.Value != b.Value) return false;
        }
        return true;
    }

    private sealed class RollbackOnFailure : IFailuresPreprocessor
    {
        public List<string> Messages { get; } = new();

        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            var messages = accessor.GetFailureMessages();
            if (messages.Count == 0) return FailureProcessingResult.Continue;
            Messages.AddRange(messages.Select(message => message.GetDescriptionText()));
            return FailureProcessingResult.ProceedWithRollBack;
        }
    }
}
