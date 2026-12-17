using System;
using System.Threading;

namespace CrimsonX.Services.Proton
{
    public static class ProtonVerificationPolicy
    {
        private static readonly AsyncLocal<bool> Silent = new();
        private static int _deferred;

        public static bool IsSilent => Silent.Value;

        public static bool Deferred => Volatile.Read(ref _deferred) != 0;

        public static IDisposable SuppressPrompt()
        {
            bool previous = Silent.Value;
            Silent.Value = true;
            return new Restore(previous);
        }

        public static void NoteDeferred() => Volatile.Write(ref _deferred, 1);

        public static void ClearDeferred() => Volatile.Write(ref _deferred, 0);

        internal static void ResetForTests()
        {
            Volatile.Write(ref _deferred, 0);
            Silent.Value = false;
        }

        private sealed class Restore : IDisposable
        {
            private readonly bool _previous;
            private bool _done;

            public Restore(bool previous) => _previous = previous;

            public void Dispose()
            {
                if (_done) return;
                _done = true;
                Silent.Value = _previous;
            }
        }
    }
}
