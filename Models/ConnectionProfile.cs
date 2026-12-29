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
    public static class ProfilePaths
    {
        public const string None = "NONE";
        public const string Default = "DEFAULT";
        public const string Warp = "WARP";
        public const string Custom = "CUSTOM";
        public const string Proton = "PROTON";

        public const string AllLocations = "ALL";
        public const string RandomLocation = "";
        public const string AutoLocation = "AUTO";
    }

    public sealed class ConnectionProfile
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = "";
        public string Color { get; set; } = "#68D391";
        public bool IsBuiltIn { get; set; }
        public bool IsPinned { get; set; }
        public ProfileEntryNode Entry { get; set; } = new ProfileEntryNode();
        public ProfileMiddleNode Middle { get; set; } = new ProfileMiddleNode();
        public ProfileExitNode Exit { get; set; } = new ProfileExitNode();

        public ConnectionProfile Clone() => new ConnectionProfile
        {
            Id = Id,
            Name = Name,
            Color = Color,
            IsBuiltIn = IsBuiltIn,
            IsPinned = IsPinned,
            Entry = Entry?.Clone() ?? new ProfileEntryNode(),
            Middle = Middle?.Clone() ?? new ProfileMiddleNode(),
            Exit = Exit?.Clone() ?? new ProfileExitNode()
        };
    }

    public sealed class ProfileEntryNode
    {
        public string Path { get; set; } = ProfilePaths.Default;
        public string Location { get; set; } = ProfilePaths.AllLocations;
        public string Engine { get; set; } = "usque";
        public string Config { get; set; } = "";
        public string ProtonCountry { get; set; } = "";

        public ProfileEntryNode Clone() => new ProfileEntryNode
        {
            Path = Path,
            Location = Location,
            Engine = Engine,
            Config = Config,
            ProtonCountry = ProtonCountry
        };
    }

    public sealed class ProfileMiddleNode
    {
        public string Path { get; set; } = ProfilePaths.None;
        public string Config { get; set; } = "";

        public ProfileMiddleNode Clone() => new ProfileMiddleNode
        {
            Path = Path,
            Config = Config
        };
    }

    public sealed class ProfileExitNode
    {
        public string Path { get; set; } = ProfilePaths.None;
        public string Location { get; set; } = ProfilePaths.RandomLocation;
        public string Config { get; set; } = "";
        public string ProtonCountry { get; set; } = "";

        public ProfileExitNode Clone() => new ProfileExitNode
        {
            Path = Path,
            Location = Location,
            Config = Config,
            ProtonCountry = ProtonCountry
        };
    }
}