namespace ArmorSync;

// Fully qualified because with UseWindowsForms + UseWPF both enabled (needed for the
// folder-browser dialog), "Application" is ambiguous between System.Windows.Application
// and System.Windows.Forms.Application.
public partial class App : System.Windows.Application
{
}
