using System;
using System.Text;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services.Proton
{
    public static class ProtonDeviceFrame
    {
        public const string FrameName = "vpn-android-v4-challenge-0";

        public const string FrameVersion = "2.0.7";

        public const string ChallengeVersion = FrameVersion;

        public const string SealedType = "me.proton.core.challenge.data.frame.ChallengeFrame.Device";

        public const string AppVersion = "android-vpn@5.20.74.0+apk";

        public const string UserAgent = "ProtonVPN/5.20.74.0 (Android 15; google Pixel 8)";

        public const string Locale = "en";

        public static JObject Build() => Wrap(Device());

        public static JObject BuildSealed()
        {
            var device = Device();
            device["type"] = SealedType;
            return Wrap(device);
        }

        private static JObject Device() => new JObject
        {
            ["v"] = FrameVersion,
            ["appLang"] = "en",
            ["timezone"] = "UTC",
            ["deviceName"] = RollingHash("Pixel 8/google shiba"),
            ["regionCode"] = "US",
            ["timezoneOffset"] = 0,
            ["isJailbreak"] = false,
            ["preferredContentSize"] = "1.0",
            ["storageCapacity"] = 128.0,
            ["isDarkmodeOn"] = false,
            ["keyboards"] = new JArray()
        };

        private static JObject Wrap(JObject device)
            => new JObject { ["Payload"] = new JObject { [FrameName] = device } };

        public static long RollingHash(string value)
        {
            long weight = 1;
            long result = 0;
            foreach (byte b in Encoding.UTF8.GetBytes(value ?? ""))
            {
                long signed = b < 128 ? b : b - 256;
                result += signed * weight;
                weight = weight * 7 % 100_000_007;
            }
            return result;
        }
    }
}
