using System.Runtime.InteropServices;

namespace IranVPN.Platform;

public static class BinaryHeaderInspector
{
    public static string InspectArchitecture(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return "missing";
            using var fs = File.OpenRead(filePath);
            using var br = new BinaryReader(fs);
            if (fs.Length < 20) return "unknown";

            var b0 = br.ReadByte();
            var b1 = br.ReadByte();
            var b2 = br.ReadByte();
            var b3 = br.ReadByte();

            // PE (Windows MZ)
            if (b0 == 0x4D && b1 == 0x5A && fs.Length >= 64)
            {
                fs.Seek(0x3C, SeekOrigin.Begin);
                var peOff = br.ReadInt32();
                if (peOff > 0 && peOff + 6 <= fs.Length)
                {
                    fs.Seek(peOff, SeekOrigin.Begin);
                    if (br.ReadUInt32() == 0x00004550)
                    {
                        var machine = br.ReadUInt16();
                        return machine switch
                        {
                            0x8664 => "x64",
                            0x014C => "x86",
                            0xAA64 => "arm64",
                            _ => $"pe-0x{machine:X4}"
                        };
                    }
                }
                return "pe-unknown";
            }

            // ELF (Linux)
            if (b0 == 0x7F && b1 == 0x45 && b2 == 0x4C && b3 == 0x46)
            {
                fs.Seek(18, SeekOrigin.Begin);
                var eMachine = br.ReadUInt16();
                return eMachine switch
                {
                    62 => "x64",
                    183 => "arm64",
                    3 => "x86",
                    40 => "arm",
                    _ => $"elf-{eMachine}"
                };
            }

            // Mach-O (macOS)
            uint magicBE = (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);
            uint magicLE = (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
            if (magicBE == 0xCAFEBABE || magicBE == 0xCAFEBABF)
                return "universal";
            if (magicLE == 0xFEEDFACF) // MH_MAGIC_64
            {
                var cpuType = br.ReadUInt32();
                return cpuType switch
                {
                    0x01000007 => "x64",
                    0x0100000C => "arm64",
                    _ => $"macho-0x{cpuType:X8}"
                };
            }

            return "unknown";
        }
        catch { return "unknown"; }
    }

    public static string ExpectedOsArchString() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        Architecture.Arm => "arm",
        _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()
    };

    public static bool MatchesOsArch(string filePath, out string actualArch, bool allowEmulatedX64OnArm64 = false)
    {
        actualArch = InspectArchitecture(filePath);
        if (actualArch is "unknown" or "universal") return actualArch != "missing";
        if (actualArch == "missing") return false;
        var expected = ExpectedOsArchString();
        if (actualArch == expected) return true;
        if (allowEmulatedX64OnArm64 && expected == "arm64" && actualArch == "x64") return true;
        return false;
    }
}
