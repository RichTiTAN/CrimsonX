/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace CrimsonX.Services
{
    // Removes the Wintun adapter instances a killed sing-box left behind.
    public static class TunAdapterCleanup
    {
        private const string WintunEnumerator = "SWD\\Wintun";
        private const uint DifRemove = 0x00000005;
        private const uint DiRemoveDeviceGlobal = 0x00000001;
        private const uint DnHasProblem = 0x00000400;
        private const uint CrSuccess = 0;
        private const uint DevPropTypeString = 0x00000012;
        private const int NameBufferChars = 128;
        private const int InstanceBufferChars = 128;

        private static readonly Guid NetClass = new Guid("4d36e972-e325-11ce-bfc1-08002be10318");
        private static readonly DevPropKey WintunNameProperty = new DevPropKey(new Guid("3361c968-2f2e-4660-b47e-699cdc4c32b9"), 3);
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        public static bool RemoveOrphans()
        {
            try
            {
                if (IsOurEngineRunning()) return false;
                Guid classGuid = NetClass;
                IntPtr deviceInfo = SetupDiGetClassDevsExW(ref classGuid, WintunEnumerator, IntPtr.Zero, 0, IntPtr.Zero, null, IntPtr.Zero);
                if (deviceInfo == IntPtr.Zero || deviceInfo == InvalidHandle) return false;
                try
                {
                    int structSize = Marshal.SizeOf<SpDevInfoData>();
                    int nameBufferBytes = NameBufferChars * sizeof(char);
                    IntPtr nameBuffer = Marshal.AllocHGlobal(nameBufferBytes);
                    try
                    {
                        var targets = new List<SpDevInfoData>();
                        var names = new List<string>();
                        var data = new SpDevInfoData { cbSize = (uint)structSize };
                        uint index = 0;
                        while (SetupDiEnumDeviceInfo(deviceInfo, index++, ref data))
                        {
                            if (IsOrphan(ref data))
                            {
                                string name = ReadWintunName(deviceInfo, ref data, nameBuffer, (uint)nameBufferBytes);
                                if (IsOurName(name))
                                {
                                    targets.Add(data);
                                    names.Add(name);
                                }
                            }
                            data = new SpDevInfoData { cbSize = (uint)structSize };
                        }
                        bool removed = false;
                        for (int i = 0; i < targets.Count; i++)
                        {
                            var target = targets[i];
                            if (Remove(deviceInfo, ref target, names[i])) removed = true;
                        }
                        return removed;
                    }
                    finally { Marshal.FreeHGlobal(nameBuffer); }
                }
                finally { SetupDiDestroyDeviceInfoList(deviceInfo); }
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return false;
            }
        }

        internal static bool IsOurName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.Equals(TunProfile.DefaultInterfaceName, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = TunProfile.DefaultInterfaceName + "-";
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            if (name.Length == prefix.Length) return false;
            for (int i = prefix.Length; i < name.Length; i++)
            {
                if (name[i] < '0' || name[i] > '9') return false;
            }
            return true;
        }

        internal static bool IsTunNameConflict(string line)
        {
            if (string.IsNullOrEmpty(line)) return false;
            return line.IndexOf("configure tun interface", StringComparison.OrdinalIgnoreCase) >= 0
                && line.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsOurEngineRunning()
        {
            string ours = MainWindow.Instance?.GetAppPath(@"Data\sing_box\sing-box.exe") ?? "";
            Process[] running;
            try { running = Process.GetProcessesByName("sing-box"); }
            catch (Exception ex) { SimpleLogger.Log(ex); return true; }
            foreach (var process in running)
            {
                using (process)
                {
                    try
                    {
                        if (ours.Length == 0 || string.Equals(process.MainModule?.FileName, ours, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch { return true; }
                }
            }
            return false;
        }

        private static bool IsOrphan(ref SpDevInfoData data)
        {
            uint status;
            uint problem;
            uint result = CM_Get_DevNode_Status(out status, out problem, data.DevInst, 0);
            return result != CrSuccess || (status & DnHasProblem) != 0;
        }

        private static string ReadWintunName(IntPtr deviceInfo, ref SpDevInfoData data, IntPtr buffer, uint bufferBytes)
        {
            var key = WintunNameProperty;
            uint type;
            uint required;
            if (!SetupDiGetDevicePropertyW(deviceInfo, ref data, ref key, out type, buffer, bufferBytes, out required, 0)) return "";
            if (type != DevPropTypeString) return "";
            return Marshal.PtrToStringUni(buffer) ?? "";
        }

        private static bool Remove(IntPtr deviceInfo, ref SpDevInfoData data, string name)
        {
            var parameters = new SpRemoveDeviceParams
            {
                ClassInstallHeader = new SpClassInstallHeader
                {
                    cbSize = (uint)Marshal.SizeOf<SpClassInstallHeader>(),
                    InstallFunction = DifRemove
                },
                Scope = DiRemoveDeviceGlobal,
                HwProfile = 0
            };
            if (!SetupDiSetClassInstallParamsW(deviceInfo, ref data, ref parameters, (uint)Marshal.SizeOf<SpRemoveDeviceParams>()))
                return false;
            if (!SetupDiCallClassInstaller(DifRemove, deviceInfo, ref data))
                return false;
            SimpleLogger.Log($"[TunAdapter] removed orphaned adapter '{name}' ({ReadInstanceId(deviceInfo, ref data)}).");
            return true;
        }

        private static string ReadInstanceId(IntPtr deviceInfo, ref SpDevInfoData data)
        {
            var buffer = new StringBuilder(InstanceBufferChars);
            uint required;
            if (!SetupDiGetDeviceInstanceIdW(deviceInfo, ref data, buffer, (uint)buffer.Capacity, out required)) return "";
            return buffer.ToString();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DevPropKey
        {
            public Guid FormatId;
            public uint PropertyId;

            public DevPropKey(Guid formatId, uint propertyId)
            {
                FormatId = formatId;
                PropertyId = propertyId;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpDevInfoData
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpClassInstallHeader
        {
            public uint cbSize;
            public uint InstallFunction;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpRemoveDeviceParams
        {
            public SpClassInstallHeader ClassInstallHeader;
            public uint Scope;
            public uint HwProfile;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevsExW(ref Guid classGuid, string? enumerator, IntPtr parent, uint flags, IntPtr deviceInfoSet, string? machineName, IntPtr reserved);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SpDevInfoData deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiGetDevicePropertyW(IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, ref DevPropKey propertyKey, out uint propertyType, IntPtr propertyBuffer, uint propertyBufferSize, out uint requiredSize, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiSetClassInstallParamsW(IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, ref SpRemoveDeviceParams classInstallParams, uint classInstallParamsSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiCallClassInstaller(uint installFunction, IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_DevNode_Status(out uint status, out uint problemNumber, uint devInst, uint flags);
    }
}
