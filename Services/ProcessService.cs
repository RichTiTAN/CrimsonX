/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CrimsonX.Services
{
    public static class ProcessService
    {
        public static Process? StartProcessDirect(string filePath, string arguments = "", string workingDirectory = "", bool hidden = true, Action<string>? onEngineError = null)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = filePath,
                    Arguments = arguments,
                    WorkingDirectory = string.IsNullOrEmpty(workingDirectory) ? "" : workingDirectory,
                    UseShellExecute = false,
                    CreateNoWindow = hidden,
                    WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
                };
                if (hidden)
                {
                    psi.RedirectStandardError = true;
                    psi.RedirectStandardOutput = true;
                }
                var process = new Process { StartInfo = psi };
                if (hidden)
                {
                    string pName = Path.GetFileName(filePath);
                    process.ErrorDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data)
                            && (e.Data.IndexOf("FATAL", StringComparison.OrdinalIgnoreCase) >= 0
                             || e.Data.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0
                             || e.Data.IndexOf("panic", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            CrimsonX.Services.SimpleLogger.Log($"[{pName}] {e.Data}");
                            try { onEngineError?.Invoke(e.Data); } catch { }
                        }
                    };
                    process.OutputDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data)
                            && (e.Data.IndexOf("FATAL", StringComparison.OrdinalIgnoreCase) >= 0
                             || e.Data.IndexOf("panic", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            CrimsonX.Services.SimpleLogger.Log($"[{pName}] {e.Data}");
                            try { onEngineError?.Invoke(e.Data); } catch { }
                        }
                    };
                }
                process.Start();
                if (hidden)
                {
                    process.BeginErrorReadLine();
                    process.BeginOutputReadLine();
                }
                try { JobManager.AddProcess(process); } catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
                try { if (!process.HasExited) process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
                return process;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Process launch failed for '{filePath}': {ex.Message}");
                return null;
            }
        }

        public static void KillProcess(int? pid)
        {
            if (pid == null) return;
            try
            {
                using var p = Process.GetProcessById(pid.Value);
                p.Kill();
            }
            catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
        }

        private static bool IsEngineName(string name)
            => name.IndexOf("xray", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("sing-box", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("sing_box", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("amnezia-box", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("crimsonipsec", StringComparison.OrdinalIgnoreCase) >= 0;

        public static void KillOrphanEngines()
        {
            int self = Environment.ProcessId;
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); return; }
            foreach (var process in all)
            {
                try
                {
                    if (process.Id == self) continue;
                    if (!IsEngineName(process.ProcessName)) continue;
                    process.Kill();
                    process.WaitForExit(1000);
                }
                catch { }
                finally
                {
                    try { process.Dispose(); } catch { }
                }
            }
        }

        public static void KillVpnProcess(int? pid)
        {
            if (pid == null) return;
            try
            {
                using var p = Process.GetProcessById(pid.Value);
                if (IsEngineName(p.ProcessName) && !p.HasExited)
                {
                    p.Kill();
                    p.WaitForExit(1000);
                }
            }
            catch (ArgumentException) { /* PID no longer exists — normal race condition */ }
            catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
        }

        public static async Task KillVpnProcessAsync(int? pid)
        {
            if (pid == null) return;
            try
            {
                using var p = Process.GetProcessById(pid.Value);
                if (IsEngineName(p.ProcessName) && !p.HasExited)
                {
                    p.Kill();
                    using var cts = new CancellationTokenSource(1000);
                    try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { }
                }
            }
            catch (ArgumentException) { }
            catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
        }

        public static void KillAppProcesses(string[] names, string[] appPaths)
        {
            foreach (var name in names)
            {
                try
                {
                    var procs = Process.GetProcessesByName(name);
                    foreach (var p in procs)
                    {
                        using (p)
                        {
                            try
                            {
                                if (appPaths.Any(path => string.Equals(path, p.MainModule?.FileName, StringComparison.OrdinalIgnoreCase)))
                                    p.Kill();
                            }
                            catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
                        }
                    }
                }
                catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
            }
        }

        public static int SweepStrayEngines(params string[] exePaths)
        {
            int killed = 0;
            foreach (string exePath in exePaths)
            {
                if (string.IsNullOrWhiteSpace(exePath)) continue;
                string name = Path.GetFileNameWithoutExtension(exePath);
                if (string.IsNullOrWhiteSpace(name)) continue;
                Process[] candidates;
                try { candidates = Process.GetProcessesByName(name); }
                catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); continue; }
                foreach (var p in candidates)
                {
                    using (p)
                    {
                        try
                        {
                            if (p.HasExited) continue;
                            if (!string.Equals(p.MainModule?.FileName, exePath, StringComparison.OrdinalIgnoreCase)) continue;
                            p.Kill();
                            p.WaitForExit(1000);
                            killed++;
                        }
                        catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
                    }
                }
            }
            if (killed > 0)
                CrimsonX.Services.SimpleLogger.Log($"[Startup] killed {killed} leftover engine process(es) so their ports are free.");
            return killed;
        }

        public static async Task UpdateBootScheduledTask(bool enable, string exePath)
        {
            const string taskName = "CrimsonX_AutoStart";
            try
            {
                if (enable)
                {
                    var args = $"/Create /F /RL HIGHEST /SC ONLOGON /TN \"{taskName}\" /TR \"\\\"{exePath}\\\"\" /DELAY 0000:05";
                    var psi = new ProcessStartInfo("schtasks.exe", args)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    };
                    using var p = Process.Start(psi);
                    if (p != null)
                    {
                        var outTask = p.StandardOutput.ReadToEndAsync();
                        var stderrTask = p.StandardError.ReadToEndAsync();
                        await p.WaitForExitAsync();
                        string outp = await outTask;
                        string err = await stderrTask;
                        if (p.ExitCode != 0)
                            throw new Exception("schtasks exit code " + p.ExitCode + " " + err + " " + outp);
                    }
                }
                else
                {
                    var args = $"/Delete /F /TN \"{taskName}\"";
                    var psi = new ProcessStartInfo("schtasks.exe", args)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    };
                    using var p = Process.Start(psi);
                    if (p != null)
                    {
                        var outTask = p.StandardOutput.ReadToEndAsync();
                        var stderrTask = p.StandardError.ReadToEndAsync();
                        await p.WaitForExitAsync();
                        string outp = await outTask;
                        string err = await stderrTask;
                        if (p.ExitCode != 0)
                            throw new Exception("schtasks exit code " + p.ExitCode + " " + err + " " + outp);
                    }
                }
                var startupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                var oldLnk = Path.Combine(startupFolder, "CrimsonX.lnk");
                if (File.Exists(oldLnk)) File.Delete(oldLnk);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Boot task error: {ex.Message}");
                throw;
            }
        }
    }
}
