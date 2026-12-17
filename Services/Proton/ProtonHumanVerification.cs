using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services.Proton
{
    public enum ProtonVerificationResult
    {
        Accepted,
        Rejected,
        Failed
    }

    public sealed class ProtonHumanVerification
    {
        private const string DefaultVerifyUrl = "https://verify.proton.me/";

        public string Token { get; init; } = "";
        public List<string> Methods { get; init; } = new();
        public string WebUrl { get; init; } = "";

        public string Url
        {
            get
            {
                if (IsHttps(WebUrl)) return WithoutEmbed(WebUrl);
                if (Token.Length == 0 || Methods.Count == 0) return "";
                return DefaultVerifyUrl
                    + "?token=" + Uri.EscapeDataString(Token)
                    + "&methods=" + Uri.EscapeDataString(string.Join(",", Methods))
                    + "&vpn=true";
            }
        }

        public string TokenType
        {
            get
            {
                if (Methods.Contains("captcha")) return "captcha";
                var ownership = Methods
                    .Where(method => method == "ownership-email" || method == "ownership-sms")
                    .Distinct()
                    .ToList();
                return ownership.Count == 0 ? "" : string.Join(",", ownership);
            }
        }

        public Dictionary<string, string>? VerificationHeaders()
        {
            string type = TokenType;
            if (Token.Length == 0 || type.Length == 0) return null;
            return new Dictionary<string, string>
            {
                ["x-pm-human-verification-token"] = Token,
                ["x-pm-human-verification-token-type"] = type
            };
        }

        public static ProtonHumanVerification? FromDetails(JObject? details)
        {
            string token = details?["HumanVerificationToken"]?.ToString() ?? "";
            var methods = (details?["HumanVerificationMethods"] as JArray)?
                .Select(t => t.ToString()).Where(s => s.Length > 0).ToList() ?? new List<string>();
            string webUrl = details?["WebUrl"]?.ToString() ?? "";
            if (token.Length == 0 || methods.Count == 0) return null;
            return new ProtonHumanVerification { Token = token, Methods = methods, WebUrl = webUrl };
        }

        private static bool IsHttps(string url)
            => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

        private static string WithoutEmbed(string url)
        {
            if (url.IndexOf("embed=", StringComparison.OrdinalIgnoreCase) < 0) return url;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
            var kept = uri.Query.TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(pair => !pair.StartsWith("embed=", StringComparison.OrdinalIgnoreCase))
                .ToList();
            return new UriBuilder(uri) { Query = string.Join("&", kept) }.Uri.ToString();
        }
    }
}
