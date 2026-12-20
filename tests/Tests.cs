using System;
using System.IO;
using System.Xml;

namespace DynabookFan
{
    internal static class Tests
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                using (Stream xaml = typeof(Tests).Assembly.GetManifestResourceStream("Main.xaml"))
                {
                    if (xaml == null) throw new InvalidDataException("Missing embedded Main.xaml");
                    using (var xml = XmlReader.Create(xaml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                    {
                        while (xml.Read()) { }
                    }
                }
                Console.WriteLine("PASS embedded Main.xaml XML");
                PolicyTests.Run();
                Console.WriteLine("PASS cooling profiles");
                ControllerTests.Run();
                Console.WriteLine("PASS controller");
                LevelsTests.Run();
                Console.WriteLine("PASS fan levels");
                ViewTests.Run(args);
                Console.WriteLine("PASS WPF demo and manual controls");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }
    }
}
