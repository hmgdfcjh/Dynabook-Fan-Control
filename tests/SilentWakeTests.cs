// Written by OpenAI Codex. See AI_DISCLOSURE.md for provenance.
using System;

namespace DynabookFan
{
    internal static class SilentWakeTests
    {
        internal static void Run()
        {
            Guid original = Guid.NewGuid(), other = Guid.NewGuid();
            using (var guard = new SilentGuard(original))
                if (guard.Original != Guid.Empty) throw new Exception("Unpublished Silent plan claimed.");

            SilentGuard.CheckOriginal(null, original);
            SilentGuard.CheckOriginal(original, original);
            try
            {
                SilentGuard.CheckOriginal(original, other);
                throw new Exception("Silent could activate a copy of a different plan after resume.");
            }
            catch (SilentPlanChangedException) { }

            const int expired = SilentGuard.ExpiredExitCode, clean = SilentGuard.Clean;
            var timeout = new TimeoutException();
            foreach (int exit in new[] { 0, expired })
            {
                // Either side can observe the missed heartbeat first.
                if (SilentGuard.Completion(exit, clean, original, original, "", null) != null ||
                    !(SilentGuard.Completion(exit, clean, original, original, "", timeout) is SilentExpiredException))
                    throw new Exception("Wrong Silent expiry result for Dispose or Apply.");

                if (!(SilentGuard.Completion(exit, clean, original, other, "", null) is SilentPlanChangedException) ||
                    !(SilentGuard.Completion(exit, SilentGuard.Changed, original, original, "", timeout)
                        is SilentPlanChangedException))
                    throw new Exception("Manual selection, including switching back to the original, must win.");
            }
            foreach (Exception error in new[] {
                SilentGuard.Completion(expired, clean, Guid.Empty, Guid.Empty, "", null),
                SilentGuard.Completion(0, clean, Guid.Empty, Guid.Empty, "", timeout),
                SilentGuard.Completion(expired, 0, original, original, "", timeout),
                SilentGuard.Completion(3, clean, original, original, "validation failed", timeout),
                SilentGuard.Completion(4, clean, original, original, "watchdog failed", null) })
                if (error == null || error is SilentExpiredException)
                    throw new Exception("Unverified Silent cleanup or child failure treated as safe expiry.");
        }
    }
}
