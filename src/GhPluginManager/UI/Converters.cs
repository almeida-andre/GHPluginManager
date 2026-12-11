using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Grid.GhPluginManager.UI
{
    /// <summary>Visible when the text is not empty; collapsed otherwise.</summary>
    public sealed class TextToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
