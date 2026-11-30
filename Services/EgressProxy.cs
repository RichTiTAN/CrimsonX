/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;

namespace CrimsonX.Services
{
    internal static class EgressProxy
    {
        internal static Func<bool> EngineRunning = DefaultEngineRunning;

        internal static Func<int> ActivePort = DefaultActivePort;

        public static int? Port()
        {
            try
            {
                if (!EngineRunning()) return null;
                int port = ActivePort();
                return port > 0 && port <= 65535 ? port : (int?)null;
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return null;
            }
        }

        private static bool DefaultEngineRunning() => MainWindow.Instance?.State.IsEngineRunning == true;

        private static int DefaultActivePort() => ExitNodeChain.ActivePort;
    }
}
