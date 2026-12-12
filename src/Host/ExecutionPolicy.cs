using System;
using System.IO;
using System.Security.Cryptography;

namespace CadAssistant
{
    // All executable operations enter here. A model response and a run request
    // cannot opt out of confirmation. Only the separate permission menu can.
    internal sealed class ExecutionPolicy
    {
        public bool fullAccess { get; set; }

        internal static ExecutionPolicy Read(SettingsStore store)
        {
            try { return store.Permissions() ?? new ExecutionPolicy(); }
            catch (Exception e) when (e is IOException || e is CryptographicException ||
                e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                return new ExecutionPolicy();
            }
        }

        internal bool Authorize(Func<bool> confirm) => fullAccess || confirm();
    }
}
