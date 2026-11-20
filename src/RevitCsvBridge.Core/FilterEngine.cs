using System;
using System.Globalization;
using System.Linq;

namespace RevitCsvBridge.Core
{
    public static class FilterEngine
    {
        public const string TaggedParameterPrefix = "tagged:";

        public static bool Matches(ElementRecord element, FilterNode filter)
        {
            if (element == null) throw new ArgumentNullException(nameof(element));
            Validate(filter, permitTaggedParameters: true);
            return MatchNode(element, filter);
        }

        /// <summary>Validates once for a batch. Keep the filter unchanged while using the predicate.</summary>
        public static Func<ElementRecord, bool> CreateMatcher(FilterNode filter) => CreateMatcher(filter, allowTaggedConditions: true);

        /// <summary>When a tag target cannot be resolved, its parameter conditions are false.</summary>
        public static Func<ElementRecord, bool> CreateMatcher(FilterNode filter, bool allowTaggedConditions)
        {
            Validate(filter, permitTaggedParameters: true);
            return element => MatchNode(element, filter, allowTaggedConditions);
        }

        internal static void Validate(FilterNode node, bool permitTaggedParameters = false)
        {
            int count = 0;
            ValidateNode(node, 0, ref count, permitTaggedParameters);
        }
        private static void ValidateNode(FilterNode node, int depth, ref int count, bool permitTaggedParameters)
        {
            Validation.Require(node != null && node.Children != null, "Filtro nulo o sin lista de condiciones.");
            Validation.Require(depth <= 8 && ++count <= 256, "El filtro supera 8 niveles o 256 condiciones/grupos.");
            if (node.Condition == null)
            {
                Validation.Require(depth == 0 || node.Children.Count > 0, "Un grupo de filtro anidado no puede estar vacío.");
                foreach (var child in node.Children) ValidateNode(child, depth + 1, ref count, permitTaggedParameters);
                return;
            }
            Validation.Require(node.Children.Count == 0, "Un filtro no puede ser condición y grupo simultáneamente.");
            var c = node.Condition;
            Validation.Definition(c.Parameter, permitTaggedParameters);
            Validation.Require(!double.IsNaN(c.NumericTolerance) && !double.IsInfinity(c.NumericTolerance) && c.NumericTolerance >= 0, "La tolerancia numérica debe ser finita y no negativa.");
            Validation.Require(Enum.IsDefined(typeof(FilterOperator), c.Operator), "Operador de filtro no válido.");
            Validation.Text(c.Value, "Valor del filtro", Validation.MaxFieldLength, true);
            if (c.Operator == FilterOperator.HasValue || c.Operator == FilterOperator.IsEmpty || c.Operator == FilterOperator.IsMissing) return;
            if (c.Operator == FilterOperator.Contains || c.Operator == FilterOperator.StartsWith)
                Validation.Require(c.Parameter.Kind == ValueKind.Text, "Contiene/comienza por requieren un parámetro de texto.");
            if (c.Operator == FilterOperator.Greater || c.Operator == FilterOperator.GreaterOrEqual || c.Operator == FilterOperator.Less || c.Operator == FilterOperator.LessOrEqual)
                Validation.Require(c.Parameter.Kind == ValueKind.Number || c.Parameter.Kind == ValueKind.Integer, "Las comparaciones de orden requieren un parámetro numérico.");
            Validation.Normalize(c.Value, c.Parameter.Kind);
        }
        internal static bool MatchNode(ElementRecord element, FilterNode node, bool allowTaggedConditions = true)
        {
            if (node.Condition == null)
            {
                if (node.Children.Count == 0) return true;
                return node.MatchAll
                    ? node.Children.All(c => MatchNode(element, c, allowTaggedConditions))
                    : node.Children.Any(c => MatchNode(element, c, allowTaggedConditions));
            }
            var condition = node.Condition;
            if (!allowTaggedConditions && condition.Parameter.Key.StartsWith(TaggedParameterPrefix, StringComparison.Ordinal))
                return false;
            Validation.Require(element.Parameters != null, "Lista de parámetros nula.");
            var matches = element.Parameters.Where(p => p != null && p.Definition != null && p.Definition.Identity == condition.Parameter.Identity).ToList();
            Validation.Require(matches.Count <= 1, "Identificador de parámetro duplicado en un elemento.");
            var parameter = matches.SingleOrDefault();
            if (condition.Operator == FilterOperator.IsMissing) return parameter == null;
            if (parameter == null) return false;
            Validation.Require(Validation.SameDefinition(parameter.Definition, condition.Parameter), "La definición del parámetro de filtro cambió; revise el preset: " + condition.Parameter.Name);
            if (condition.Operator == FilterOperator.HasValue) return parameter.HasValue && parameter.ExportValue.Length > 0;
            if (condition.Operator == FilterOperator.IsEmpty) return !parameter.HasValue || parameter.ExportValue.Length == 0;
            if (!parameter.HasValue) return false;
            var left = Validation.Normalize(parameter.ExportValue, condition.Parameter.Kind);
            var right = Validation.Normalize(condition.Value, condition.Parameter.Kind);
            var comparison = condition.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (condition.Parameter.Kind == ValueKind.Number)
            {
                double difference = double.Parse(left, CultureInfo.InvariantCulture) - double.Parse(right, CultureInfo.InvariantCulture);
                double tolerance = condition.NumericTolerance;
                switch (condition.Operator)
                {
                    case FilterOperator.Equal: return Math.Abs(difference) <= tolerance;
                    case FilterOperator.NotEqual: return Math.Abs(difference) > tolerance;
                    case FilterOperator.Greater: return difference > tolerance;
                    case FilterOperator.GreaterOrEqual: return difference >= -tolerance;
                    case FilterOperator.Less: return difference < -tolerance;
                    case FilterOperator.LessOrEqual: return difference <= tolerance;
                }
            }
            switch (condition.Operator)
            {
                case FilterOperator.Equal: return string.Equals(left, right, comparison);
                case FilterOperator.NotEqual: return !string.Equals(left, right, comparison);
                case FilterOperator.Contains: return left.IndexOf(right, comparison) >= 0;
                case FilterOperator.StartsWith: return left.StartsWith(right, comparison);
                default:
                    double a = double.Parse(left, CultureInfo.InvariantCulture), b = double.Parse(right, CultureInfo.InvariantCulture);
                    switch (condition.Operator)
                    {
                        case FilterOperator.Greater: return a > b;
                        case FilterOperator.GreaterOrEqual: return a >= b;
                        case FilterOperator.Less: return a < b;
                        case FilterOperator.LessOrEqual: return a <= b;
                        default: throw new FormatException("Operador no admitido.");
                    }
            }
        }
    }
}
