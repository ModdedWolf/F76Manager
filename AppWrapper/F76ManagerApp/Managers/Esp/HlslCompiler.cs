using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace F76ManagerApp.Managers.Esp
{
    public static class HlslCompiler
    {
        private const uint D3DCOMPILE_OPTIMIZATION_LEVEL3 = 1u << 15;

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DShaderMacro
        {
            public IntPtr Name;
            public IntPtr Definition;
        }

        [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ID3DBlob
        {
            [PreserveSig] IntPtr GetBufferPointer();
            [PreserveSig] UIntPtr GetBufferSize();
        }

        [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int D3DCompile(
            byte[] srcData, UIntPtr srcDataSize,
            [MarshalAs(UnmanagedType.LPStr)] string? sourceName,
            [In] D3DShaderMacro[]? defines,
            IntPtr include,
            [MarshalAs(UnmanagedType.LPStr)] string entryPoint,
            [MarshalAs(UnmanagedType.LPStr)] string target,
            uint flags1, uint flags2,
            out ID3DBlob? code, out ID3DBlob? errorMsgs);

        public static byte[] Compile(string source, string entryPoint, string target, IReadOnlyDictionary<string, string>? defines = null)
        {
            var allocated = new List<IntPtr>();
            try
            {
                D3DShaderMacro[]? macros = null;
                if (defines != null && defines.Count > 0)
                {
                    macros = new D3DShaderMacro[defines.Count + 1];
                    int i = 0;
                    foreach (var kv in defines)
                    {
                        IntPtr n = Marshal.StringToHGlobalAnsi(kv.Key);
                        IntPtr d = Marshal.StringToHGlobalAnsi(kv.Value);
                        allocated.Add(n);
                        allocated.Add(d);
                        macros[i++] = new D3DShaderMacro { Name = n, Definition = d };
                    }
                }

                byte[] src = Encoding.ASCII.GetBytes(source);
                int hr = D3DCompile(src, (UIntPtr)src.Length, "stealth.hlsl", macros, IntPtr.Zero,
                    entryPoint, target, D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, out var code, out var errors);
                try
                {
                    if (hr < 0 || code == null)
                    {
                        string msg = ReadText(errors);
                        throw new InvalidOperationException(
                            $"Shader compile failed (0x{hr:X8}){(string.IsNullOrWhiteSpace(msg) ? "" : ": " + msg.Trim())}");
                    }
                    return ReadBytes(code);
                }
                finally
                {
                    if (code != null) Marshal.ReleaseComObject(code);
                    if (errors != null) Marshal.ReleaseComObject(errors);
                }
            }
            finally
            {
                foreach (var p in allocated) Marshal.FreeHGlobal(p);
            }
        }

        private static byte[] ReadBytes(ID3DBlob blob)
        {
            int size = checked((int)blob.GetBufferSize().ToUInt64());
            var bytes = new byte[size];
            Marshal.Copy(blob.GetBufferPointer(), bytes, 0, size);
            return bytes;
        }

        private static string ReadText(ID3DBlob? blob)
        {
            if (blob == null) return "";
            try { return Encoding.ASCII.GetString(ReadBytes(blob)).TrimEnd('\0'); }
            catch { return ""; }
        }
    }
}
