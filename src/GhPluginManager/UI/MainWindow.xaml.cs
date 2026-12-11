using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace Grid.GhPluginManager.UI
{
    public partial class MainWindow : Window
    {
        public MainWindow(MainViewModel vm)
        {
            InitializeComponent();
            DataContext = vm;
            vm.Confirm = text => MessageBox.Show(this, text, "GH Plug-in Manager", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            InputBindings.Add(new KeyBinding(new RelayCommand(_ => { Search.Focus(); Search.SelectAll(); }), Key.F, ModifierKeys.Control));
            InputBindings.Add(new KeyBinding(vm.Refresh, Key.F5, ModifierKeys.None));
        }

        void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        void Close_Click(object sender, RoutedEventArgs e) => Close();

        void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            Search.Clear();
            Search.Focus();
        }

        static PluginRow RowOf(object sender) => (sender as FrameworkElement)?.DataContext as PluginRow;

        void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            PluginRow row = RowOf(sender);
            if (row == null)
                return;
            string location = row.Entry.Location;
            if (File.Exists(location))
                Start("explorer.exe", "/select,\"" + location + "\"");
            else if (Directory.Exists(location))
                Start("explorer.exe", "\"" + location + "\"");
            else if (row.Entry.Folder != null && Directory.Exists(row.Entry.Folder))
                Start("explorer.exe", "\"" + row.Entry.Folder + "\"");
        }

        void OpenExamples_Click(object sender, RoutedEventArgs e)
        {
            string folder = RowOf(sender)?.Entry.Examples.OpenFolder;
            if (folder != null && Directory.Exists(folder))
                Start("explorer.exe", "\"" + folder + "\"");
        }

        void OpenWebsite_Click(object sender, RoutedEventArgs e)
        {
            string url = RowOf(sender)?.WebsiteUrl;
            if (url != null)
                Start(url, null);
        }

        void DeleteProfile_Click(object sender, RoutedEventArgs e)
        {
            var vm = (MainViewModel)DataContext;
            var profile = vm.SelectedProfile;
            if (profile == null)
                return;
            if (MessageBox.Show(this, "Delete the profile \"" + profile.Name + "\"?", "GH Plug-in Manager",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                vm.DeleteSelectedProfile();
        }

        void SearchFood4Rhino_Click(object sender, RoutedEventArgs e)
        {
            string url = RowOf(sender)?.Food4RhinoSearch;
            if (url != null)
                Start(url, null);
        }

        void CopyPath_Click(object sender, RoutedEventArgs e) => Copy(RowOf(sender)?.Entry.Location);

        void CopyName_Click(object sender, RoutedEventArgs e) => Copy(RowOf(sender)?.Name);

        static void Copy(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Another program holds the clipboard; nothing to do.
            }
        }

        static void Start(string file, string args)
        {
            try
            {
                Process.Start(new ProcessStartInfo(file, args ?? "") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                MessageBox.Show("Could not open it:\n\n" + ex.Message, "GH Plug-in Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
