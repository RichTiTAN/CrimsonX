/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;

namespace CrimsonX.Models
{
    [Flags]
    public enum ProfileField : ulong
    {
        None = 0,
        EnableWarp = 1UL << 0,
        WarpEngine = 1UL << 1,
        WarpEngineChosen = 1UL << 2,
        WarpProtocol = 1UL << 3,
        WarpFamily = 1UL << 4,
        WarpFamilyChosen = 1UL << 5,
        WarpSniCustom = 1UL << 6,
        WarpSni = 1UL << 7,
        WarpConnections = 1UL << 8,
        EnableExcludedContinents = 1UL << 9,
        ExcludedContinents = 1UL << 10,
        EnableCustomConfigs = 1UL << 11,
        CustomConfig1 = 1UL << 12,
        CustomConfig1Enabled = 1UL << 13,
        CustomConfig1Auto = 1UL << 14,
        CustomConfig2 = 1UL << 15,
        CustomConfig2Enabled = 1UL << 16,
        CustomConfig2Auto = 1UL << 17,
        ExitNodeSource = 1UL << 18,
        ExitNodeCountry = 1UL << 19,
        ExitNodeAuto = 1UL << 20,
        ExitNodeSuspended = 1UL << 21,
        EnableV2rayChain = 1UL << 22,
        V2rayChainJson = 1UL << 23,
        ExitNodeCustomJson = 1UL << 24,
        ExitNodeCustomEnabled = 1UL << 25,
        ProtonCountry = 1UL << 26,
        WarpFields = EnableWarp | WarpEngine | WarpEngineChosen | WarpProtocol | WarpFamily | WarpFamilyChosen | WarpSniCustom | WarpSni | WarpConnections,
        RegionFields = EnableExcludedContinents | ExcludedContinents,
        CustomFields = EnableCustomConfigs | CustomConfig1 | CustomConfig1Enabled | CustomConfig1Auto | CustomConfig2 | CustomConfig2Enabled | CustomConfig2Auto,
        ExitFields = ExitNodeSource | ExitNodeCountry | ExitNodeAuto | ExitNodeSuspended | EnableV2rayChain | V2rayChainJson | ExitNodeCustomJson | ExitNodeCustomEnabled | ProtonCountry,
        All = WarpFields | RegionFields | CustomFields | ExitFields
    }

    public sealed class ProfileSnapshot
    {
        public bool EnableWarp { get; set; }
        public string WarpEngine { get; set; } = "usque";
        public bool WarpEngineChosen { get; set; }
        public string WarpProtocol { get; set; } = "masque-h2";
        public string WarpFamily { get; set; } = "dual";
        public bool WarpFamilyChosen { get; set; }
        public bool WarpSniCustom { get; set; }
        public string WarpSni { get; set; } = "";
        public int WarpConnections { get; set; } = 1;
        public bool EnableExcludedContinents { get; set; }
        public List<string> ExcludedContinents { get; set; } = new List<string>();
        public bool EnableCustomConfigs { get; set; }
        public string CustomConfig1 { get; set; } = "";
        public bool CustomConfig1Enabled { get; set; } = true;
        public bool CustomConfig1Auto { get; set; }
        public string CustomConfig2 { get; set; } = "";
        public bool CustomConfig2Enabled { get; set; } = true;
        public bool CustomConfig2Auto { get; set; }
        public string ExitNodeSource { get; set; } = "CUSTOM";
        public string ExitNodeCountry { get; set; } = "";
        public bool ExitNodeAuto { get; set; }
        public bool ExitNodeSuspended { get; set; }
        public bool EnableV2rayChain { get; set; }
        public string V2rayChainJson { get; set; } = "";
        public string ExitNodeCustomJson { get; set; } = "";
        public bool ExitNodeCustomEnabled { get; set; }
        public string ProtonCountry { get; set; } = "";

        public static ProfileSnapshot Capture(AppConfig cfg)
        {
            var snapshot = new ProfileSnapshot();
            snapshot.Read(cfg);
            return snapshot;
        }

        public void Read(AppConfig cfg)
        {
            if (cfg == null) return;
            EnableWarp = cfg.EnableWarp;
            WarpEngine = cfg.WarpEngine ?? "";
            WarpEngineChosen = cfg.WarpEngineChosen;
            WarpProtocol = cfg.WarpProtocol ?? "";
            WarpFamily = cfg.WarpFamily ?? "";
            WarpFamilyChosen = cfg.WarpFamilyChosen;
            WarpSniCustom = cfg.WarpSniCustom;
            WarpSni = cfg.WarpSni ?? "";
            WarpConnections = cfg.WarpConnections;
            EnableExcludedContinents = cfg.EnableExcludedContinents;
            ExcludedContinents = new List<string>(cfg.ExcludedContinents ?? new List<string>());
            EnableCustomConfigs = cfg.EnableCustomConfigs;
            CustomConfig1 = cfg.CustomConfig1 ?? "";
            CustomConfig1Enabled = cfg.CustomConfig1Enabled;
            CustomConfig1Auto = cfg.CustomConfig1Auto;
            CustomConfig2 = cfg.CustomConfig2 ?? "";
            CustomConfig2Enabled = cfg.CustomConfig2Enabled;
            CustomConfig2Auto = cfg.CustomConfig2Auto;
            ExitNodeSource = cfg.ExitNodeSource ?? "";
            ExitNodeCountry = cfg.ExitNodeCountry ?? "";
            ExitNodeAuto = cfg.ExitNodeAuto;
            ExitNodeSuspended = cfg.ExitNodeSuspended;
            EnableV2rayChain = cfg.EnableV2rayChain;
            V2rayChainJson = cfg.V2rayChainJson ?? "";
            ExitNodeCustomJson = cfg.ExitNodeCustomJson ?? "";
            ExitNodeCustomEnabled = cfg.ExitNodeCustomEnabled;
            ProtonCountry = cfg.ProtonCountry ?? "";
        }

        public void Write(AppConfig cfg, ProfileField fields)
        {
            if (cfg == null) return;
            if (fields.HasFlag(ProfileField.EnableWarp)) cfg.EnableWarp = EnableWarp;
            if (fields.HasFlag(ProfileField.WarpEngine)) cfg.WarpEngine = WarpEngine ?? "";
            if (fields.HasFlag(ProfileField.WarpEngineChosen)) cfg.WarpEngineChosen = WarpEngineChosen;
            if (fields.HasFlag(ProfileField.WarpProtocol)) cfg.WarpProtocol = WarpProtocol ?? "";
            if (fields.HasFlag(ProfileField.WarpFamily)) cfg.WarpFamily = WarpFamily ?? "";
            if (fields.HasFlag(ProfileField.WarpFamilyChosen)) cfg.WarpFamilyChosen = WarpFamilyChosen;
            if (fields.HasFlag(ProfileField.WarpSniCustom)) cfg.WarpSniCustom = WarpSniCustom;
            if (fields.HasFlag(ProfileField.WarpSni)) cfg.WarpSni = WarpSni ?? "";
            if (fields.HasFlag(ProfileField.WarpConnections)) cfg.WarpConnections = WarpConnections;
            if (fields.HasFlag(ProfileField.EnableExcludedContinents)) cfg.EnableExcludedContinents = EnableExcludedContinents;
            if (fields.HasFlag(ProfileField.ExcludedContinents)) cfg.ExcludedContinents = new List<string>(ExcludedContinents ?? new List<string>());
            if (fields.HasFlag(ProfileField.EnableCustomConfigs)) cfg.EnableCustomConfigs = EnableCustomConfigs;
            if (fields.HasFlag(ProfileField.CustomConfig1)) cfg.CustomConfig1 = CustomConfig1 ?? "";
            if (fields.HasFlag(ProfileField.CustomConfig1Enabled)) cfg.CustomConfig1Enabled = CustomConfig1Enabled;
            if (fields.HasFlag(ProfileField.CustomConfig1Auto)) cfg.CustomConfig1Auto = CustomConfig1Auto;
            if (fields.HasFlag(ProfileField.CustomConfig2)) cfg.CustomConfig2 = CustomConfig2 ?? "";
            if (fields.HasFlag(ProfileField.CustomConfig2Enabled)) cfg.CustomConfig2Enabled = CustomConfig2Enabled;
            if (fields.HasFlag(ProfileField.CustomConfig2Auto)) cfg.CustomConfig2Auto = CustomConfig2Auto;
            if (fields.HasFlag(ProfileField.ExitNodeSource)) cfg.ExitNodeSource = ExitNodeSource ?? "";
            if (fields.HasFlag(ProfileField.ExitNodeCountry)) cfg.ExitNodeCountry = ExitNodeCountry ?? "";
            if (fields.HasFlag(ProfileField.ExitNodeAuto)) cfg.ExitNodeAuto = ExitNodeAuto;
            if (fields.HasFlag(ProfileField.ExitNodeSuspended)) cfg.ExitNodeSuspended = ExitNodeSuspended;
            if (fields.HasFlag(ProfileField.EnableV2rayChain)) cfg.EnableV2rayChain = EnableV2rayChain;
            if (fields.HasFlag(ProfileField.V2rayChainJson)) cfg.V2rayChainJson = V2rayChainJson ?? "";
            if (fields.HasFlag(ProfileField.ExitNodeCustomJson)) cfg.ExitNodeCustomJson = ExitNodeCustomJson ?? "";
            if (fields.HasFlag(ProfileField.ExitNodeCustomEnabled)) cfg.ExitNodeCustomEnabled = ExitNodeCustomEnabled;
            if (fields.HasFlag(ProfileField.ProtonCountry)) cfg.ProtonCountry = ProtonCountry ?? "";
        }

        public ProfileField Changed(AppConfig cfg, ProfileField fields)
        {
            ProfileField changed = ProfileField.None;
            if (cfg == null) return changed;
            if (fields.HasFlag(ProfileField.EnableWarp) && cfg.EnableWarp != EnableWarp) changed |= ProfileField.EnableWarp;
            if (fields.HasFlag(ProfileField.WarpEngine) && !string.Equals(cfg.WarpEngine ?? "", WarpEngine ?? "", StringComparison.Ordinal)) changed |= ProfileField.WarpEngine;
            if (fields.HasFlag(ProfileField.WarpEngineChosen) && cfg.WarpEngineChosen != WarpEngineChosen) changed |= ProfileField.WarpEngineChosen;
            if (fields.HasFlag(ProfileField.WarpProtocol) && !string.Equals(cfg.WarpProtocol ?? "", WarpProtocol ?? "", StringComparison.Ordinal)) changed |= ProfileField.WarpProtocol;
            if (fields.HasFlag(ProfileField.WarpFamily) && !string.Equals(cfg.WarpFamily ?? "", WarpFamily ?? "", StringComparison.Ordinal)) changed |= ProfileField.WarpFamily;
            if (fields.HasFlag(ProfileField.WarpFamilyChosen) && cfg.WarpFamilyChosen != WarpFamilyChosen) changed |= ProfileField.WarpFamilyChosen;
            if (fields.HasFlag(ProfileField.WarpSniCustom) && cfg.WarpSniCustom != WarpSniCustom) changed |= ProfileField.WarpSniCustom;
            if (fields.HasFlag(ProfileField.WarpSni) && !string.Equals(cfg.WarpSni ?? "", WarpSni ?? "", StringComparison.Ordinal)) changed |= ProfileField.WarpSni;
            if (fields.HasFlag(ProfileField.WarpConnections) && cfg.WarpConnections != WarpConnections) changed |= ProfileField.WarpConnections;
            if (fields.HasFlag(ProfileField.EnableExcludedContinents) && cfg.EnableExcludedContinents != EnableExcludedContinents) changed |= ProfileField.EnableExcludedContinents;
            if (fields.HasFlag(ProfileField.ExcludedContinents) && !SameList(cfg.ExcludedContinents, ExcludedContinents)) changed |= ProfileField.ExcludedContinents;
            if (fields.HasFlag(ProfileField.EnableCustomConfigs) && cfg.EnableCustomConfigs != EnableCustomConfigs) changed |= ProfileField.EnableCustomConfigs;
            if (fields.HasFlag(ProfileField.CustomConfig1) && !string.Equals(cfg.CustomConfig1 ?? "", CustomConfig1 ?? "", StringComparison.Ordinal)) changed |= ProfileField.CustomConfig1;
            if (fields.HasFlag(ProfileField.CustomConfig1Enabled) && cfg.CustomConfig1Enabled != CustomConfig1Enabled) changed |= ProfileField.CustomConfig1Enabled;
            if (fields.HasFlag(ProfileField.CustomConfig1Auto) && cfg.CustomConfig1Auto != CustomConfig1Auto) changed |= ProfileField.CustomConfig1Auto;
            if (fields.HasFlag(ProfileField.CustomConfig2) && !string.Equals(cfg.CustomConfig2 ?? "", CustomConfig2 ?? "", StringComparison.Ordinal)) changed |= ProfileField.CustomConfig2;
            if (fields.HasFlag(ProfileField.CustomConfig2Enabled) && cfg.CustomConfig2Enabled != CustomConfig2Enabled) changed |= ProfileField.CustomConfig2Enabled;
            if (fields.HasFlag(ProfileField.CustomConfig2Auto) && cfg.CustomConfig2Auto != CustomConfig2Auto) changed |= ProfileField.CustomConfig2Auto;
            if (fields.HasFlag(ProfileField.ExitNodeSource) && !string.Equals(cfg.ExitNodeSource ?? "", ExitNodeSource ?? "", StringComparison.Ordinal)) changed |= ProfileField.ExitNodeSource;
            if (fields.HasFlag(ProfileField.ExitNodeCountry) && !string.Equals(cfg.ExitNodeCountry ?? "", ExitNodeCountry ?? "", StringComparison.Ordinal)) changed |= ProfileField.ExitNodeCountry;
            if (fields.HasFlag(ProfileField.ExitNodeAuto) && cfg.ExitNodeAuto != ExitNodeAuto) changed |= ProfileField.ExitNodeAuto;
            if (fields.HasFlag(ProfileField.ExitNodeSuspended) && cfg.ExitNodeSuspended != ExitNodeSuspended) changed |= ProfileField.ExitNodeSuspended;
            if (fields.HasFlag(ProfileField.EnableV2rayChain) && cfg.EnableV2rayChain != EnableV2rayChain) changed |= ProfileField.EnableV2rayChain;
            if (fields.HasFlag(ProfileField.V2rayChainJson) && !string.Equals(cfg.V2rayChainJson ?? "", V2rayChainJson ?? "", StringComparison.Ordinal)) changed |= ProfileField.V2rayChainJson;
            if (fields.HasFlag(ProfileField.ExitNodeCustomJson) && !string.Equals(cfg.ExitNodeCustomJson ?? "", ExitNodeCustomJson ?? "", StringComparison.Ordinal)) changed |= ProfileField.ExitNodeCustomJson;
            if (fields.HasFlag(ProfileField.ExitNodeCustomEnabled) && cfg.ExitNodeCustomEnabled != ExitNodeCustomEnabled) changed |= ProfileField.ExitNodeCustomEnabled;
            if (fields.HasFlag(ProfileField.ProtonCountry) && !string.Equals(cfg.ProtonCountry ?? "", ProtonCountry ?? "", StringComparison.Ordinal)) changed |= ProfileField.ProtonCountry;
            return changed;
        }

        private static bool SameList(List<string> first, List<string> second)
        {
            var a = first ?? new List<string>();
            var b = second ?? new List<string>();
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!string.Equals(a[i] ?? "", b[i] ?? "", StringComparison.Ordinal)) return false;
            return true;
        }

        public ProfileSnapshot Clone()
        {
            var copy = new ProfileSnapshot();
            copy.EnableWarp = EnableWarp;
            copy.WarpEngine = WarpEngine;
            copy.WarpEngineChosen = WarpEngineChosen;
            copy.WarpProtocol = WarpProtocol;
            copy.WarpFamily = WarpFamily;
            copy.WarpFamilyChosen = WarpFamilyChosen;
            copy.WarpSniCustom = WarpSniCustom;
            copy.WarpSni = WarpSni;
            copy.WarpConnections = WarpConnections;
            copy.EnableExcludedContinents = EnableExcludedContinents;
            copy.ExcludedContinents = new List<string>(ExcludedContinents ?? new List<string>());
            copy.EnableCustomConfigs = EnableCustomConfigs;
            copy.CustomConfig1 = CustomConfig1;
            copy.CustomConfig1Enabled = CustomConfig1Enabled;
            copy.CustomConfig1Auto = CustomConfig1Auto;
            copy.CustomConfig2 = CustomConfig2;
            copy.CustomConfig2Enabled = CustomConfig2Enabled;
            copy.CustomConfig2Auto = CustomConfig2Auto;
            copy.ExitNodeSource = ExitNodeSource;
            copy.ExitNodeCountry = ExitNodeCountry;
            copy.ExitNodeAuto = ExitNodeAuto;
            copy.ExitNodeSuspended = ExitNodeSuspended;
            copy.EnableV2rayChain = EnableV2rayChain;
            copy.V2rayChainJson = V2rayChainJson;
            copy.ExitNodeCustomJson = ExitNodeCustomJson;
            copy.ExitNodeCustomEnabled = ExitNodeCustomEnabled;
            copy.ProtonCountry = ProtonCountry;
            return copy;
        }
    }
}