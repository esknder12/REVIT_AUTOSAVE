namespace SafeSave.Licensing
{
    /// <summary>
    /// SINGLE licensing hook, kept deliberately trivial for the office release
    /// (spec: "Leave a single point in the code where licensing can be added").
    ///
    /// Before selling, replace <see cref="IsLicensed"/> with a real check
    /// (Autodesk App Store entitlement, signed licence file, ...). No other code
    /// should ever branch on licensing directly.
    /// </summary>
    public static class LicenseGate
    {
        public const string Edition = "Office";

        public static bool IsLicensed()
        {
            // TODO (pre-sale): return the real entitlement result here.
            return true;
        }
    }
}
