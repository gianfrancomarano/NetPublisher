using System;
using System.Globalization;
using System.Windows.Data;
using NetPublisher.Models;

namespace NetPublisher.UI
{
    public sealed class ShellFileIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var item = value as FtpExplorerItem;
            if (item == null)
                return null;
            return ShellIconHelper.ForItem(item.IsDirectory, item.Name);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
