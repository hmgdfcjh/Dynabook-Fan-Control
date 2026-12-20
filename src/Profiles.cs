using System;
using Microsoft.Win32;

namespace DynabookFan
{
    internal static class Profiles
    {
        private const string Key = @"HKEY_CURRENT_USER\Software\DynabookFanControl";

        internal static Mode Decode(object name)
        {
            switch (name as string)
            {
                case "Boost": return Mode.Boost;
                case "Enhanced": return Mode.Enhanced;
                default: return Mode.Silent;
            }
        }

        internal static Mode Load()
        {
            try { return Decode(Registry.GetValue(Key, "Profile", null)); }
            catch (System.Security.SecurityException) { return Mode.Silent; }
            catch (UnauthorizedAccessException) { return Mode.Silent; }
            catch (System.IO.IOException) { return Mode.Silent; }
        }

        internal static void Save(Mode mode)
        {
            if (mode != Mode.Silent && mode != Mode.Enhanced && mode != Mode.Boost)
                throw new ArgumentOutOfRangeException("mode");
            Registry.SetValue(Key, "Profile", mode.ToString(), RegistryValueKind.String);
        }
    }
}
