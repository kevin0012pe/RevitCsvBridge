using System;
using System.Globalization;
using System.Windows.Data;
using RevitCsvBridge.Core;

namespace RevitCsvBridge.ViewModels;

public sealed class ParameterScopeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is ParameterScope.Type ? "Tipo" : "Instancia";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
