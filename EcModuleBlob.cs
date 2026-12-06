namespace FanControl.T14AMDPlugin
{
    /// <summary>
    /// The signed ThinkPadECMMIO PawnIO module (.bin), embedded as Base64.
    ///
    /// FORMAT - PENDING: this is a placeholder. The real payload is the
    /// RSA-signed module produced by namazso in the PawnIO.Modules release
    /// that merges PR #162 (https://github.com/namazso/PawnIO.Modules/pull/162):
    ///
    ///     [4-byte sig_len LE][RSA-2048 PKCS#1 signature][raw .amx]
    ///
    /// Only modules signed with namazso's key load into the WHQL PawnIO.sys,
    /// so this placeholder intentionally returns nothing: the plugin starts
    /// in its degraded (unavailable) state until the signed blob is embedded.
    ///
    /// To embed:  build\embed-ec-blob.ps1  ThinkPadECMMIO.bin
    /// </summary>
    internal static class EcModuleBlob
    {
        private const string B64 = "";

        public static byte[] Data()
        {
            if (B64.Length == 0)
                return null;

            return System.Convert.FromBase64String(B64);
        }
    }
}
