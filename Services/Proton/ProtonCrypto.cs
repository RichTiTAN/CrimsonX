using System;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.X509;

namespace CrimsonX.Services.Proton
{
    public sealed class ProtonKeyMaterial
    {
        public byte[] Seed { get; private set; } = Array.Empty<byte>();

        public string PublicKeyPem { get; private set; } = "";

        public byte[] X25519Private { get; private set; } = Array.Empty<byte>();

        public byte[] X25519Public { get; private set; } = Array.Empty<byte>();

        public string WireGuardPrivateKey => Convert.ToBase64String(X25519Private);

        public static ProtonKeyMaterial Generate() => FromSeed(RandomNumberGenerator.GetBytes(32));

        public static ProtonKeyMaterial FromSeed(byte[] seed)
        {
            if (seed == null || seed.Length != 32)
                throw new ArgumentException("seed must be 32 bytes", nameof(seed));
            var signer = new Ed25519PrivateKeyParameters(seed, 0);
            var edPublic = signer.GeneratePublicKey();
            byte[] spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(edPublic).GetDerEncoded();
            string pem = "-----BEGIN PUBLIC KEY-----\n"
                + Convert.ToBase64String(spki, Base64FormattingOptions.InsertLineBreaks)
                + "\n-----END PUBLIC KEY-----\n";
            byte[] hash = SHA512.HashData(seed);
            byte[] scalar = new byte[32];
            Array.Copy(hash, scalar, 32);
            scalar[0] &= 248;
            scalar[31] &= 127;
            scalar[31] |= 64;
            var xpriv = new X25519PrivateKeyParameters(scalar, 0);
            byte[] xpub = xpriv.GeneratePublicKey().GetEncoded();
            return new ProtonKeyMaterial
            {
                Seed = (byte[])seed.Clone(),
                PublicKeyPem = pem,
                X25519Private = scalar,
                X25519Public = xpub
            };
        }
    }
}
