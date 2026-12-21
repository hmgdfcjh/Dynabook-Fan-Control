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
                SensorTests.Run();
                Console.WriteLine("PASS CPU times, sample recovery and bounded failures");
                PowerSourceTests.Run();
                Console.WriteLine("PASS AC and battery source changes");
                PolicyTests.Run();
                Console.WriteLine("PASS cooling profiles");
                ControllerTests.Run();
                Console.WriteLine("PASS controller");
                LevelsTests.Run();
                Console.WriteLine("PASS fan levels");
                SilentTunerTests.Run();
                if (PowerCopy.Limited(0, 1600) != 1600 || PowerCopy.Limited(950, 1600) != 950
                    || PowerCopy.Limited(2400, 1600) != 1600)
                    throw new Exception("Silent must respect stricter limits");
                Console.WriteLine("PASS quiet CPU tuning and user ceilings");
                SilentWakeTests.Run();
                WakeCycleTests.Run();
                TrayIconTests.Run();
                Console.WriteLine("PASS watchdog expiry, wake timing and grayscale tray icon");
                ViewTests.Run(args);
                Console.WriteLine("PASS compact panel, three profiles, tray and exit");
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
