using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using RevitCsvBridge.Core;
using ParameterDefinition = RevitCsvBridge.Core.ParameterDefinition;
using ParameterValue = RevitCsvBridge.Core.ParameterValue;

namespace Kebimsky.Services
{
    /// <summary>Exact parameter identities and culture-independent value conversion.</summary>
    internal sealed class RevitParameterAccessor
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly Document _document;

        internal RevitParameterAccessor(Document document) { _document = document; }

        internal List<ParameterValue> ReadAll(Element owner, ParameterScope scope,
            IReadOnlyDictionary<string, ParameterDefinition>? exportedDefinitions = null,
            ISet<string>? includedIdentities = null)
        {
            var result = new List<ParameterValue>();
            var identities = new HashSet<string>(StringComparer.Ordinal);
            foreach (Parameter parameter in owner.Parameters)
            {
                if (parameter.StorageType == StorageType.None || parameter.Definition == null) continue;
                var key = GetKey(owner, parameter);
                if (key == null) continue; // A parameter without a persistent identity cannot be round-tripped.
                var identity = scope + ":" + key;
                if (includedIdentities != null && !includedIdentities.Contains(identity)) continue;
                ParameterDefinition? exportedDefinition = null;
                exportedDefinitions?.TryGetValue(identity, out exportedDefinition);
                var value = Read(owner, parameter, scope, exportedDefinition);
                if (!identities.Add(value.Definition.Identity))
                    throw new InvalidOperationException("El elemento " + ElementIds.GetValue(owner.Id) +
                        " contiene dos parámetros con la misma identidad técnica: " + value.Definition.Name + ".");
                result.Add(value);
            }
            return result;
        }

        internal Parameter Resolve(Element owner, ParameterDefinition definition)
        {
            if (definition == null || string.IsNullOrEmpty(definition.Key) || definition.Key[0] == '$')
                throw new InvalidOperationException("Las columnas de identificación son de solo lectura.");
            // Never fall back to a localized/display name or switch instance/type owners.
            var matches = owner.Parameters.Cast<Parameter>()
                .Where(p => p.Definition != null && string.Equals(GetKey(owner, p), definition.Key, StringComparison.Ordinal))
                .ToList();
            if (matches.Count != 1)
                throw new InvalidOperationException(matches.Count == 0
                    ? "No existe el parámetro «" + definition.Name + "» con la identidad exportada."
                    : "La identidad del parámetro «" + definition.Name + "» es ambigua.");
            return matches[0];
        }

        internal ParameterValue Read(Element owner, Parameter parameter, ParameterScope scope,
            ParameterDefinition? exportedDefinition = null)
        {
            var dataType = parameter.Definition.GetDataType();
            var kind = GetKind(parameter, dataType);
            var definition = new ParameterDefinition
            {
                Key = GetKey(owner, parameter) ?? throw new InvalidOperationException("El parámetro no tiene una identidad persistente."), Name = parameter.Definition.Name, Scope = scope,
                Kind = kind, SpecId = dataType?.TypeId ?? ""
            };
            if (kind == ValueKind.Number)
            {
                var measurable = dataType != null && UnitUtils.IsMeasurableSpec(dataType);
                // During import the saved unit is authoritative, even when project units changed.
                var savedUnit = exportedDefinition?.UnitId;
                if (measurable)
                {
                    var unit = exportedDefinition == null ? parameter.GetUnitTypeId() : new ForgeTypeId(savedUnit ?? "");
                    if (!UnitUtils.IsValidUnit(dataType, unit))
                        throw new InvalidOperationException("La unidad registrada para «" + definition.Name + "» no es válida.");
                    definition.UnitId = unit.TypeId;
                    definition.UnitLabel = LabelUtils.GetLabelForUnit(unit);
                }
                else if (!string.IsNullOrEmpty(savedUnit))
                    throw new InvalidOperationException("El parámetro «" + definition.Name + "» no admite la unidad registrada.");
            }

            var value = new ParameterValue
            {
                Definition = definition, OwnerUniqueId = owner.UniqueId, HasValue = parameter.HasValue,
                // Built-in integer fields can encode enums. Generic numeric writes are not safe without a converter.
                CanWrite = !parameter.IsReadOnly && kind != ValueKind.ElementReference &&
                    !(kind == ValueKind.Integer && definition.Key.StartsWith("builtin:", StringComparison.Ordinal))
            };
            if (!value.HasValue) return value;
            switch (kind)
            {
                case ValueKind.Text:
                    value.RawValue = value.ExportValue = parameter.AsString() ?? "";
                    break;
                case ValueKind.Boolean:
                    value.RawValue = parameter.AsInteger().ToString(Invariant);
                    value.ExportValue = parameter.AsInteger() == 0 ? "false" : "true";
                    break;
                case ValueKind.Integer:
                    value.RawValue = value.ExportValue = parameter.AsInteger().ToString(Invariant);
                    break;
                case ValueKind.Number:
                    var number = parameter.AsDouble();
                    EnsureFinite(number, definition.Name);
                    // RawValue stays exact (internal units) for change detection; the CSV shows readable values.
                    value.RawValue = number.ToString("G17", Invariant);
                    value.ExportValue = InvariantNumber.FormatDisplay(string.IsNullOrEmpty(definition.UnitId) ? number :
                        UnitUtils.ConvertFromInternalUnits(number, new ForgeTypeId(definition.UnitId)));
                    break;
                case ValueKind.ElementReference:
                    value.RawValue = value.ExportValue = ElementIds.GetValue(parameter.AsElementId()).ToString(Invariant);
                    break;
            }
            return value;
        }

        internal object ParseNewValue(ParameterDefinition definition, string text)
        {
            if (text == null) throw new FormatException("El valor propuesto no puede ser nulo.");
            switch (definition.Kind)
            {
                case ValueKind.Text: return text;
                case ValueKind.Integer:
                    if (!int.TryParse(text, NumberStyles.AllowLeadingSign, Invariant, out var integer))
                        throw new FormatException("«" + definition.Name + "» requiere un entero de 32 bits.");
                    return integer;
                case ValueKind.Boolean:
                    if (!bool.TryParse(text, out var boolean))
                        throw new FormatException("«" + definition.Name + "» requiere true o false.");
                    return boolean ? 1 : 0;
                case ValueKind.Number:
                    if (!double.TryParse(text, NumberStyles.Float, Invariant, out var number))
                        throw new FormatException("«" + definition.Name + "» requiere un número con punto decimal.");
                    EnsureFinite(number, definition.Name);
                    var converted = string.IsNullOrEmpty(definition.UnitId) ? number :
                        UnitUtils.ConvertToInternalUnits(number, new ForgeTypeId(definition.UnitId));
                    EnsureFinite(converted, definition.Name);
                    return converted;
                default: throw new InvalidOperationException("Las referencias a elementos solo se pueden exportar.");
            }
        }

        internal static void Set(Parameter parameter, object value)
        {
            bool success;
            if (value is string text) success = parameter.Set(text);
            else if (value is int integer) success = parameter.Set(integer);
            else if (value is double number) success = parameter.Set(number);
            else throw new InvalidOperationException("Tipo de valor de parámetro no admitido.");
            if (!success) throw new InvalidOperationException("Revit rechazó la asignación del parámetro «" + parameter.Definition.Name + "».");
        }

        internal static bool EqualsAssigned(Parameter parameter, object value)
        {
            if (value is string text)
                return string.Equals(parameter.AsString() ?? "", text, StringComparison.Ordinal);
            if (!parameter.HasValue) return false;
            if (value is int integer) return parameter.AsInteger() == integer;
            if (value is double number)
            {
                // A few ULPs cover unit conversion/serialization without accepting a material value change.
                var actual = parameter.AsDouble();
                var tolerance = Math.Max(Math.Abs(actual), Math.Abs(number)) * 1e-14;
                return Math.Abs(actual - number) <= tolerance;
            }
            return false;
        }

        private string? GetKey(Element owner, Parameter parameter)
        {
            var id = ElementIds.GetValue(parameter.Id);
            if (id < -1) return "builtin:" + id.ToString(Invariant);
            if (parameter.IsShared) return "shared:" + parameter.GUID.ToString("D").ToLowerInvariant();
            if (_document.GetElement(parameter.Id) is ParameterElement parameterElement)
                return "project:" + parameterElement.UniqueId;
            var family = (owner as FamilyInstance)?.Symbol?.Family ?? (owner as FamilySymbol)?.Family;
            return family == null || id == -1 ? null : "family:" + family.UniqueId + ":" + id.ToString(Invariant);
        }

        private static ValueKind GetKind(Parameter parameter, ForgeTypeId dataType)
        {
            switch (parameter.StorageType)
            {
                case StorageType.String: return ValueKind.Text;
                case StorageType.Integer: return dataType != null && dataType == SpecTypeId.Boolean.YesNo ? ValueKind.Boolean : ValueKind.Integer;
                case StorageType.Double: return ValueKind.Number;
                case StorageType.ElementId: return ValueKind.ElementReference;
                default: throw new InvalidOperationException("Almacenamiento de parámetro no admitido.");
            }
        }

        private static void EnsureFinite(double number, string name)
        {
            if (double.IsNaN(number) || double.IsInfinity(number))
                throw new FormatException("El parámetro «" + name + "» contiene un número fuera del rango válido.");
        }
    }
}
