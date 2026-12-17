using System.Globalization;

namespace CrimsonX.Services.Proton
{
    public sealed class ProtonNode
    {
        public string LogicalId { get; set; } = "";
        public string PhysicalId { get; set; } = "";
        public string Endpoint { get; set; } = "";
        public int Port { get; set; }
        public string PublicKey { get; set; } = "";
        public string Country { get; set; } = "";
        public string City { get; set; } = "";
        public string Name { get; set; } = "";
        public int Load { get; set; } = 100;
    }

    public static class ProtonWireGuard
    {
        public const string ClientAddress = "10.2.0.2/32";
        public const string Dns = "10.2.0.1";
        public const string AllowedIps = "0.0.0.0/0, ::/0";
        public const int Keepalive = 60;

        public static string Build(ProtonKeyMaterial keys, ProtonNode node)
        {
            return "[Interface]\n"
                + "PrivateKey = " + keys.WireGuardPrivateKey + "\n"
                + "Address = " + ClientAddress + "\n"
                + "DNS = " + Dns + "\n\n"
                + "[Peer]\n"
                + "PublicKey = " + node.PublicKey + "\n"
                + "AllowedIPs = " + AllowedIps + "\n"
                + "Endpoint = " + node.Endpoint + ":" + node.Port.ToString(CultureInfo.InvariantCulture) + "\n"
                + "PersistentKeepalive = " + Keepalive.ToString(CultureInfo.InvariantCulture) + "\n";
        }
    }
}
