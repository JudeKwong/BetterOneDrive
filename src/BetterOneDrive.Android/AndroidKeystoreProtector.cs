using System.Security.Cryptography;
using Android.Security.Keystore;
using BetterOneDrive.Core.Auth;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Java.Security;

namespace BetterOneDrive.Mobile;

/// <summary>
/// Encrypts saved OneDrive sessions with an AES-GCM key generated inside the Android Keystore.
/// The key never leaves the Keystore; ciphertext layout is [ivLength][iv][ciphertext+tag].
/// </summary>
public sealed class AndroidKeystoreProtector : ITokenProtector
{
    private const string KeyStoreName = "AndroidKeyStore";
    private const string Alias = "BetterOneDrive.Session.v1";
    private const string Transformation = "AES/GCM/NoPadding";

    public bool IsEncrypted => true;

    public byte[] Protect(byte[] plaintext)
    {
        try
        {
            var cipher = Cipher.GetInstance(Transformation) ?? throw new CryptographicException("AES-GCM 不可用。");
            cipher.Init(Javax.Crypto.CipherMode.EncryptMode, GetOrCreateKey());
            var iv = cipher.GetIV() ?? throw new CryptographicException("无法获取 IV。");
            var encrypted = cipher.DoFinal(plaintext) ?? [];
            var output = new byte[1 + iv.Length + encrypted.Length];
            output[0] = (byte)iv.Length;
            Buffer.BlockCopy(iv, 0, output, 1, iv.Length);
            Buffer.BlockCopy(encrypted, 0, output, 1 + iv.Length, encrypted.Length);
            return output;
        }
        catch (Exception ex) when (ex is not CryptographicException)
        {
            throw new CryptographicException("Keystore 加密失败：" + ex.Message, ex);
        }
    }

    public byte[] Unprotect(byte[] ciphertext)
    {
        try
        {
            if (ciphertext.Length < 2)
            {
                throw new CryptographicException("加密会话数据不完整。");
            }

            var ivLength = ciphertext[0];
            if (ivLength <= 0 || 1 + ivLength >= ciphertext.Length)
            {
                throw new CryptographicException("加密会话数据不完整。");
            }

            var iv = new byte[ivLength];
            Buffer.BlockCopy(ciphertext, 1, iv, 0, ivLength);
            var data = new byte[ciphertext.Length - 1 - ivLength];
            Buffer.BlockCopy(ciphertext, 1 + ivLength, data, 0, data.Length);
            var cipher = Cipher.GetInstance(Transformation) ?? throw new CryptographicException("AES-GCM 不可用。");
            cipher.Init(Javax.Crypto.CipherMode.DecryptMode, GetOrCreateKey(), new GCMParameterSpec(128, iv));
            return cipher.DoFinal(data) ?? [];
        }
        catch (Exception ex) when (ex is not CryptographicException)
        {
            throw new CryptographicException("Keystore 解密失败：" + ex.Message, ex);
        }
    }

    private static IKey GetOrCreateKey()
    {
        var keyStore = KeyStore.GetInstance(KeyStoreName) ?? throw new CryptographicException("Android Keystore 不可用。");
        keyStore.Load(null);
        if (keyStore.GetKey(Alias, null) is IKey existing)
        {
            return existing;
        }

        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, KeyStoreName)
                        ?? throw new CryptographicException("无法创建 Keystore 密钥生成器。");
        var builder = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm!)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone!)
            .SetRandomizedEncryptionRequired(true);
        generator.Init(builder.Build());
        return generator.GenerateKey() ?? throw new CryptographicException("无法生成 Keystore 密钥。");
    }
}
