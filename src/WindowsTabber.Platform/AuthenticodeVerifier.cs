using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WindowsTabber.Platform;

public sealed record PayloadVerificationResult(bool IsValid, string? Error, string? SignerSubject = null);

public interface IUpdatePayloadVerifier
{
    PayloadVerificationResult VerifyFile(string filePath, string expectedSha256Hex);
}

/// <summary>
/// Fail-closed updater payload verifier checking both streaming SHA-256 (constant-time)
/// and native Windows Authenticode signatures via WinVerifyTrust (no reflection, AOT-safe).
/// </summary>
public sealed unsafe class AuthenticodeVerifier : IUpdatePayloadVerifier
{
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint CertQueryObjectFile = 1;
    private const uint CertQueryContentFlagPkcs7SignedEmbed = 0x400;
    private const uint CertQueryFormatFlagBinary = 2;
    private const uint CertNameSimpleDisplayType = 4;
    private const uint CmsgSignerInfoParam = 6;
    private const uint CertFindSubjectCert = 0x000B0000;
    private const uint X509AndPkcs7Encoding = 0x00010001;
    private static readonly Guid WintrustActionGenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    private readonly string? _requiredSignerSubstring;

    /// <summary>
    /// Creates a fail-closed verifier. Pass <paramref name="requiredSignerSubstring"/> to pin
    /// the expected leaf Authenticode publisher subject (recommended for signed public releases).
    /// </summary>
    public AuthenticodeVerifier(string? requiredSignerSubstring = null) =>
        _requiredSignerSubstring = string.IsNullOrWhiteSpace(requiredSignerSubstring) ? null : requiredSignerSubstring.Trim();

    public PayloadVerificationResult VerifyFile(string filePath, string expectedSha256Hex)
    {
        if (!File.Exists(filePath)) { return new(false, "Downloaded update file is missing."); }
        if (!VerifySha256(filePath, expectedSha256Hex)) { return new(false, "SHA-256 checksum mismatch."); }

        PayloadVerificationResult sig = VerifyAuthenticode(filePath);
        if (!sig.IsValid) { return sig; }

        if (_requiredSignerSubstring is not null
            && (sig.SignerSubject is null || !sig.SignerSubject.Contains(_requiredSignerSubstring, StringComparison.OrdinalIgnoreCase)))
        {
            return new(false, $"Authenticode signer '{sig.SignerSubject ?? "unknown"}' does not match expected publisher.");
        }

        return sig;
    }

    public static bool VerifySha256(string filePath, string expectedHex)
    {
        if (!File.Exists(filePath) || string.IsNullOrWhiteSpace(expectedHex)) { return false; }
        byte[] expectedBytes;
        try { expectedBytes = Convert.FromHexString(expectedHex.Trim()); }
        catch (FormatException) { return false; }
        if (expectedBytes.Length != 32) { return false; }

        using FileStream fs = File.OpenRead(filePath);
        byte[] actualBytes = SHA256.HashData(fs);
        return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    public static string ComputeSha256Hex(string filePath)
    {
        using FileStream fs = File.OpenRead(filePath);
        return Convert.ToHexStringLower(SHA256.HashData(fs));
    }

    public static PayloadVerificationResult VerifyAuthenticode(string filePath)
    {
        if (!File.Exists(filePath)) { return new(false, "File does not exist."); }
        fixed (char* pPath = filePath)
        {
            WinTrustFileInfo fileInfo = new() { StructSize = (uint)sizeof(WinTrustFileInfo), FilePath = pPath };
            WinTrustData data = new()
            {
                StructSize = (uint)sizeof(WinTrustData),
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeWholeChain,
                UnionChoice = WtdChoiceFile,
                FileInfo = &fileInfo,
                StateAction = WtdStateActionVerify
            };
            Guid action = WintrustActionGenericVerifyV2;
            int status = WinVerifyTrust(0, &action, &data);
            data.StateAction = WtdStateActionClose;
            _ = WinVerifyTrust(0, &action, &data);

            if (status != 0)
            {
                return new(false, $"Authenticode signature verification failed (0x{status:X8}).");
            }
        }

        return new(true, null, TryReadSignerSubject(filePath));
    }

    private static string? TryReadSignerSubject(string filePath)
    {
        nint store = 0, msg = 0;
        fixed (char* pPath = filePath)
        {
            bool ok = CryptQueryObject(
                CertQueryObjectFile, pPath, CertQueryContentFlagPkcs7SignedEmbed, CertQueryFormatFlagBinary,
                0, out _, out _, out _, &store, &msg, 0);
            if (!ok || store == 0)
            {
                if (store != 0) { _ = CertCloseStore(store, 0); }
                if (msg != 0) { _ = CryptMsgClose(msg); }
                return null;
            }
        }

        try
        {
            nint cert = FindLeafSignerCert(store, msg);
            if (cert == 0) { return null; }
            try
            {
                uint chars = CertGetNameStringW(cert, CertNameSimpleDisplayType, 0, 0, null, 0);
                if (chars <= 1) { return null; }
                char[] buf = new char[chars];
                fixed (char* pBuf = buf)
                {
                    uint copied = CertGetNameStringW(cert, CertNameSimpleDisplayType, 0, 0, pBuf, chars);
                    return copied > 1 ? new string(pBuf, 0, (int)copied - 1) : null;
                }
            }
            finally { _ = CertFreeCertificateContext(cert); }
        }
        finally
        {
            _ = CertCloseStore(store, 0);
            if (msg != 0) { _ = CryptMsgClose(msg); }
        }
    }

    private static nint FindLeafSignerCert(nint store, nint msg)
    {
        if (msg == 0) { return 0; }
        uint size = 0;
        if (!CryptMsgGetParam(msg, CmsgSignerInfoParam, 0, null, &size) || size < (uint)sizeof(CmsgSignerInfo)) { return 0; }
        byte[] buf = new byte[size];
        fixed (byte* pBuf = buf)
        {
            if (!CryptMsgGetParam(msg, CmsgSignerInfoParam, 0, pBuf, &size)) { return 0; }
            CmsgSignerInfo* signer = (CmsgSignerInfo*)pBuf;
            CertInfo lookup = new() { Issuer = signer->Issuer, SerialNumber = signer->SerialNumber };
            return CertFindCertificateInStore(store, X509AndPkcs7Encoding, 0, CertFindSubjectCert, &lookup, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct CryptoApiBlob { public uint CbData; public nint PbData; }
    [StructLayout(LayoutKind.Sequential)] private struct CryptAlgorithmId { public nint ObjId; public CryptoApiBlob Parameters; }
    [StructLayout(LayoutKind.Sequential)] private struct CryptBitBlob { public uint CbData; public nint PbData; public uint UnusedBits; }
    [StructLayout(LayoutKind.Sequential)] private struct CertPublicKeyInfo { public CryptAlgorithmId Algorithm; public CryptBitBlob PublicKey; }
    [StructLayout(LayoutKind.Sequential)] private struct CmsgSignerInfo { public uint Version; public CryptoApiBlob Issuer; public CryptoApiBlob SerialNumber; }
    [StructLayout(LayoutKind.Sequential)] private struct CertInfo { public uint Version; public CryptoApiBlob SerialNumber; public CryptAlgorithmId SignatureAlgorithm; public CryptoApiBlob Issuer; public long NotBefore; public long NotAfter; public CryptoApiBlob Subject; public CertPublicKeyInfo PublicKeyInfo; public CryptBitBlob IssuerUniqueId; public CryptBitBlob SubjectUniqueId; public uint ExtensionCount; public nint Extensions; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo { public uint StructSize; public char* FilePath; public nint FileHandle; public Guid* KnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint StructSize; public nint PolicyCallbackData, SipClientData;
        public uint UiChoice, RevocationChecks, UnionChoice;
        public WinTrustFileInfo* FileInfo;
        public uint StateAction; public nint StateData, UrlReference;
        public uint ProvFlags, UiContext; public nint SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(nint hwnd, Guid* pgActionId, WinTrustData* pWvtData);

    [DllImport("crypt32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptQueryObject(uint dwObjectType, void* pvObject, uint dwExpectedContentTypeFlags, uint dwExpectedFormatTypeFlags, uint dwFlags, out uint pdwMsgAndCertEncodingType, out uint pdwContentType, out uint pdwFormatType, nint* phCertStore, nint* phMsg, nint ppvContext);

    [DllImport("crypt32.dll", ExactSpelling = true)] private static extern bool CryptMsgGetParam(nint hCryptMsg, uint dwParamType, uint dwIndex, void* pvData, uint* pcbData);
    [DllImport("crypt32.dll", ExactSpelling = true)] private static extern nint CertFindCertificateInStore(nint hCertStore, uint dwCertEncodingType, uint dwFindFlags, uint dwFindType, void* pvFindPara, nint pPrevCertContext);
    [DllImport("crypt32.dll", ExactSpelling = true)] private static extern bool CertFreeCertificateContext(nint pCertContext);
    [DllImport("crypt32.dll", ExactSpelling = true)] private static extern bool CertCloseStore(nint hCertStore, uint dwFlags);
    [DllImport("crypt32.dll", ExactSpelling = true)] private static extern bool CryptMsgClose(nint hCryptMsg);
    [DllImport("crypt32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CertGetNameStringW(nint pCertContext, uint dwType, uint dwFlags, nint pvTypePara, char* pszNameString, uint cchNameString);
}
