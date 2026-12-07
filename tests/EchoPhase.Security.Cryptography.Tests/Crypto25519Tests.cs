// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace EchoPhase.Security.Cryptography.Tests
{
    public class Crypto25519Tests : IClassFixture<Fixture>
    {
        private readonly ITestOutputHelper _output;
        private readonly ICrypto25519 _svc;

        public Crypto25519Tests(Fixture fixture, ITestOutputHelper output)
        {
            _output = output;
            _svc = fixture.Provider.GetRequiredService<ICrypto25519>();
        }

        [Fact]
        public void SignVerify_Ed25519_Works()
        {
            var (pub, sec) = _svc.GenerateEd25519KeyPair();
            byte[] msg = Encoding.UTF8.GetBytes("test-message");
            byte[] sig = _svc.SignDetached(msg, sec);
            Assert.True(_svc.VerifyDetached(msg, sig, pub));
        }

        [Theory]
        [InlineData(AeadChoice.AesGcm)]
        [InlineData(AeadChoice.ChaCha20Poly1305)]
        [InlineData(AeadChoice.XChaCha20Poly1305)]
        public void EncryptDecrypt_X25519_MessagePack_Works(AeadChoice aead)
        {
            var (pub, sec) = _svc.GenerateX25519KeyPair();
            byte[] msg = Encoding.UTF8.GetBytes("hello x25519! " + aead.ToString());

            byte[] mp = _svc.EncryptToMessagePack(msg, pub, aead);
            byte[] pt = _svc.DecryptFromMessagePack(mp, sec);
            Assert.Equal(msg, pt);
        }

        [Theory]
        [InlineData(AeadChoice.AesGcm)]
        [InlineData(AeadChoice.ChaCha20Poly1305)]
        [InlineData(AeadChoice.XChaCha20Poly1305)]
        public void EncryptDecrypt_X25519_Json_Works(AeadChoice aead)
        {
            var (pub, sec) = _svc.GenerateX25519KeyPair();
            byte[] msg = Encoding.UTF8.GetBytes("hello x25519! " + aead.ToString());

            string json = _svc.EncryptToJson(msg, pub, aead);
            byte[] pt = _svc.DecryptFromJson(json, sec);
            Assert.Equal(msg, pt);
        }
    }
}
