using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RemoteManager.Sessions
{
    /// <summary>
    /// Hosts the Microsoft Remote Desktop ActiveX control (mstscax.dll, built into Windows)
    /// without generated interop assemblies: the control is driven late-bound through IDispatch.
    /// </summary>
    public sealed class RdpAxHost : System.Windows.Forms.AxHost
    {
        // Newest first. Picks the first one registered on this PC.
        private static readonly (string Clsid, string Name)[] Candidates =
        {
            ("a0c63c30-f08d-4ab4-907c-34905d770c7d", "MsRdpClient10NotSafeForScripting"),
            ("8b918b82-7985-4c24-89df-c33ad2bbfbcd", "MsRdpClient9NotSafeForScripting"),
        };

        private RdpAxHost(string clsid) : base(clsid) { }

        public static RdpAxHost Create()
        {
            foreach (var (clsid, _) in Candidates)
            {
                using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{{{clsid}}}");
                if (key != null) return new RdpAxHost(clsid);
            }
            throw new InvalidOperationException(
                "The Microsoft Remote Desktop ActiveX control (mstscax.dll, version 9 or later) is not registered on this PC.");
        }

        /// <summary>The underlying COM object (IMsRdpClient9/10 + friends).</summary>
        public object? Ocx => GetOcx();
    }

    /// <summary>
    /// IMsTscNonScriptable is not reachable through IDispatch, so the password is set through this
    /// vtable interface. Only the first method (put_ClearTextPassword) is declared and used.
    /// </summary>
    [ComImport]
    [Guid("C1E6743A-41C1-4A74-832A-0DD06C1C7A0E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMsTscNonScriptable
    {
        [DispId(1)]
        string ClearTextPassword { [param: MarshalAs(UnmanagedType.BStr)] set; }
    }
}
