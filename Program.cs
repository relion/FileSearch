using System;
using System.Text;
using System.Windows.Forms;

namespace FileSearch
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Needed for Windows-1255 (Hebrew) text files.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // Explorer passes a drive as "D:\" which arrives as D:" — normalize it.
            string folder = args.Length > 0 ? args[0].Trim().Trim('"') : null;
            if (folder != null && folder.EndsWith(":")) folder += "\\";
            Application.Run(new MainForm(folder));
        }
    }
}
