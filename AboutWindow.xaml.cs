using System.Reflection;
using System.Windows;

namespace VibeSee;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();

        var version = Assembly.GetExecutingAssembly().GetName().Version
            ?? throw new InvalidOperationException("The application assembly has no version.");
        VersionLabel.Text = $"VibeSee {version.ToString(3)} (x64)";
    }
}
