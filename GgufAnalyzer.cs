// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Text;

namespace HFDownloader.CSharp;

/// <summary>
/// Lightweight GGUF header parser + repo type detection.
/// Implements the core of the original Go `analyze` command:
/// detects the repo type (GGUF / Transformers / Diffusers / LoRA / dataset),
/// and for GGUF models reads the header (first bytes over HTTP Range) to report
/// architecture, parameter count, quantization and estimated RAM.
/// </summary>
public static class GgufAnalyzer
{
    // GGUF value types
    private const uint TypeUint8 = 0, TypeInt8 = 1, TypeUint16 = 2, TypeInt16 = 3,
        TypeUint32 = 4, TypeInt32 = 5, TypeFloat32 = 6, TypeBool = 7, TypeString = 8,
        TypeArray = 9, TypeUint64 = 10, TypeInt64 = 11, TypeFloat64 = 12;

    /// <summary>Detected repository type.</summary>
    public enum RepoType
    {
        Unknown, Gguf, Transformers, Diffusers, Lora, Dataset
    }

    public static string TypeName(RepoType t) => t switch
    {
        RepoType.Gguf => "gguf",
        RepoType.Transformers => "transformers",
        RepoType.Diffusers => "diffusers",
        RepoType.Lora => "lora",
        RepoType.Dataset => "dataset",
        _ => "unknown",
    };

    public static string TypeDescription(RepoType t) => t switch
    {
        RepoType.Gguf => "GGUF quantized model (llama.cpp, Ollama)",
        RepoType.Transformers => "PyTorch/transformers model (safetensors or .bin weights)",
        RepoType.Diffusers => "Diffusers pipeline (model_index.json)",
        RepoType.Lora => "LoRA / adapter (adapter_config.json)",
        RepoType.Dataset => "HuggingFace dataset",
        _ => "unknown repository layout",
    };

    /// <summary>
    /// Detects the repo type from the file tree.
    /// </summary>
    public static RepoType DetectType(IEnumerable<string> filePaths)
    {
        var hasConfigJson = false;
        var hasSafetensorsOrBin = false;
        var hasGguf = false;
        var hasModelIndex = false;
        var hasAdapterConfig = false;
        var hasDatasetFile = false;

        foreach (var path in filePaths)
        {
            var name = path.ToLowerInvariant();
            if (name.EndsWith(".gguf") || name.EndsWith(".ggml"))
                hasGguf = true;
            if (name.EndsWith(".safetensors") || name.EndsWith(".bin") || name.EndsWith(".pt"))
                hasSafetensorsOrBin = true;
            if (name.EndsWith("config.json"))
                hasConfigJson = true;
            if (name.EndsWith("model_index.json"))
                hasModelIndex = true;
            if (name.EndsWith("adapter_config.json"))
                hasAdapterConfig = true;
            if (name.EndsWith(".jsonl") || name.EndsWith(".parquet") || name.EndsWith(".csv") || name.EndsWith(".arrow"))
                hasDatasetFile = true;
        }

        if (hasGguf) return RepoType.Gguf;
        if (hasModelIndex) return RepoType.Diffusers;
        if (hasAdapterConfig) return RepoType.Lora;
        if (hasConfigJson && hasSafetensorsOrBin) return RepoType.Transformers;
        if (hasConfigJson) return RepoType.Transformers;
        if (hasDatasetFile) return RepoType.Dataset;
        return RepoType.Unknown;
    }

    /// <summary>
    /// Result of a GGUF header parse.
    /// </summary>
    public sealed class GgufInfo
    {
        public string Architecture { get; set; } = "";
        public string Name { get; set; } = "";
        public long ParameterCount { get; set; }
        public string SizeLabel { get; set; } = "";
        public int FileType { get; set; } = -1;
        public long ContextLength { get; set; }
        public ulong TensorCount { get; set; }
        public uint Version { get; set; }
        public int HeaderBytesRead { get; set; }
    }

    /// <summary>
    /// Parses a GGUF header from raw bytes. Returns null when the data does not
    /// look like a GGUF file (magic mismatch or truncated).
    /// </summary>
    public static GgufInfo? ParseHeader(byte[] data)
    {
        if (data.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4)) != 0x46554747)
            return null;

        var info = new GgufInfo();
        var pos = 4;
        info.Version = ReadU32(data, ref pos);
        info.TensorCount = ReadU64(data, ref pos);
        var kvCount = ReadU64(data, ref pos);

        for (ulong i = 0; i < kvCount && pos < data.Length; i++)
        {
            var key = ReadString(data, ref pos);
            if (pos + 4 > data.Length) break;
            var type = ReadU32(data, ref pos);

            switch (key)
            {
                case "general.architecture":
                    info.Architecture = ReadString(data, ref pos);
                    break;
                case "general.name":
                    info.Name = ReadString(data, ref pos);
                    break;
                case "general.parameter_count":
                    info.ParameterCount = ReadIntValue(data, ref pos, type);
                    break;
                case "general.file_type":
                    info.FileType = (int)ReadIntValue(data, ref pos, type);
                    break;
                case "general.size_label":
                    info.SizeLabel = ReadString(data, ref pos);
                    if (info.ParameterCount <= 0)
                        info.ParameterCount = ParseSizeLabel(info.SizeLabel);
                    break;
                case "llama.context_length":
                case "qwen2.context_length":
                case "gemma.context_length":
                case "mistral.context_length":
                case "gpt2.context_length":
                    info.ContextLength = ReadIntValue(data, ref pos, type);
                    break;
                default:
                    if (!SkipValue(data, ref pos, type))
                        return info;
                    break;
            }
        }

        info.HeaderBytesRead = pos;

        // Some GGUF files put parameter_count after huge tokenizer arrays that
        // may exceed the fetched window; fall back to the size label when present.
        if (info.ParameterCount <= 0 && !string.IsNullOrEmpty(info.SizeLabel))
            info.ParameterCount = ParseSizeLabel(info.SizeLabel);

        return info;
    }

    /// <summary>
    /// Parses "630M", "7B", "13.5B" style labels into a parameter count.
    /// </summary>
    public static long ParseSizeLabel(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return 0;
        var s = label.Trim().ToUpperInvariant();
        double mult = 1;
        if (s.EndsWith("B")) { mult = 1_000_000_000; s = s[..^1]; }
        else if (s.EndsWith("M")) { mult = 1_000_000; s = s[..^1]; }
        else if (s.EndsWith("K")) { mult = 1_000; s = s[..^1]; }
        if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
            return (long)(v * mult);
        return 0;
    }

    /// <summary>
    /// Estimated bytes per parameter for a GGUF file type. Used for RAM estimates.
    /// </summary>
    public static double BytesPerParam(int fileType) => fileType switch
    {
        0 => 4.0,        // F32
        1 => 2.0,        // F16
        2 => 0.5625,     // Q4_0
        3 => 0.625,      // Q4_1
        6 => 0.6875,     // Q5_0
        7 => 0.75,       // Q5_1
        8 => 1.0625,     // Q8_0
        9 => 1.125,      // Q8_1
        10 => 0.34375,   // Q2_K
        11 => 0.4375,    // Q3_K
        12 => 0.5625,    // Q4_K
        13 => 0.6875,    // Q5_K
        14 => 0.8125,    // Q6_K
        15 => 1.0625,    // Q8_K
        16 => 0.3125,    // IQ2_XXS
        17 => 0.34375,   // IQ2_XS
        18 => 0.375,     // IQ3_XXS
        19 => 0.25,      // IQ1_S
        20 => 0.5625,    // IQ4_NL
        21 => 0.4375,    // IQ3_S
        22 => 0.4375,    // IQ3_M
        23 => 0.34375,   // IQ2_S
        24 => 0.34375,   // IQ2_M
        25 => 0.5625,    // IQ4_XS
        26 => 0.25,      // IQ1_M
        27 => 2.0,       // BF16
        _ => 1.0,
    };

    /// <summary>Human name of a GGUF file type.</summary>
    public static string FileTypeName(int fileType) => fileType switch
    {
        0 => "F32", 1 => "F16", 2 => "Q4_0", 3 => "Q4_1", 6 => "Q5_0", 7 => "Q5_1",
        8 => "Q8_0", 9 => "Q8_1", 10 => "Q2_K", 11 => "Q3_K", 12 => "Q4_K", 13 => "Q5_K",
        14 => "Q6_K", 15 => "Q8_K", 16 => "IQ2_XXS", 17 => "IQ2_XS", 18 => "IQ3_XXS",
        19 => "IQ1_S", 20 => "IQ4_NL", 21 => "IQ3_S", 22 => "IQ3_M", 23 => "IQ2_S",
        24 => "IQ2_M", 25 => "IQ4_XS", 26 => "IQ1_M", 27 => "BF16",
        _ => $"type-{fileType}",
    };

    /// <summary>Estimated RAM for the model given params and file type (bytes).</summary>
    public static double EstimateRam(GgufInfo info)
    {
        if (info.ParameterCount <= 0) return 0;
        return info.ParameterCount * BytesPerParam(info.FileType);
    }

    private static uint ReadU32(byte[] d, ref int p) { var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p)); p += 4; return v; }
    private static int ReadInt32(byte[] d, ref int p) { var v = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p)); p += 4; return v; }
    private static ulong ReadU64(byte[] d, ref int p) { var v = BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(p)); p += 8; return v; }
    private static long ReadInt64(byte[] d, ref int p) { var v = BinaryPrimitives.ReadInt64LittleEndian(d.AsSpan(p)); p += 8; return v; }

    private static string ReadString(byte[] d, ref int p)
    {
        if (p + 8 > d.Length) return "";
        var len = ReadU64(d, ref p);
        if (p + (int)len > d.Length) { p = d.Length; return ""; }
        var s = Encoding.UTF8.GetString(d, p, (int)len);
        p += (int)len;
        return s;
    }

    /// <summary>
    /// Reads an integer-typed value regardless of the GGUF storage type
    /// (uint32/uint64/int32/int64/float32 are all valid for numeric metadata).
    /// </summary>
    private static long ReadIntValue(byte[] d, ref int p, uint type)
    {
        switch (type)
        {
            case TypeUint8:
            case TypeInt8:
            case TypeBool:
                if (p + 1 > d.Length) return 0;
                return d[p++];
            case TypeUint16:
            case TypeInt16:
                if (p + 2 > d.Length) return 0;
                var v16 = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p));
                p += 2;
                return v16;
            case TypeUint32:
            case TypeInt32:
            case TypeFloat32:
                if (p + 4 > d.Length) return 0;
                var v32 = type == TypeFloat32
                    ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p)))
                    : BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p));
                p += 4;
                return (long)v32;
            case TypeUint64:
            case TypeInt64:
            case TypeFloat64:
                if (p + 8 > d.Length) return 0;
                var v64 = type == TypeFloat64
                    ? BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(d.AsSpan(p)))
                    : BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(p));
                p += 8;
                return (long)v64;
            default:
                return 0;
        }
    }

    private static bool SkipValue(byte[] d, ref int p, uint type)
    {
        switch (type)
        {
            case TypeUint8:
            case TypeInt8:
            case TypeBool:
                p += 1;
                break;
            case TypeUint16:
            case TypeInt16:
                p += 2;
                break;
            case TypeUint32:
            case TypeInt32:
            case TypeFloat32:
                p += 4;
                break;
            case TypeUint64:
            case TypeInt64:
            case TypeFloat64:
                p += 8;
                break;
            case TypeString:
                ReadString(d, ref p);
                break;
            case TypeArray:
                if (p + 8 > d.Length) return false;
                var elemType = ReadU32(d, ref p);
                var count = ReadU64(d, ref p);
                for (ulong i = 0; i < count; i++)
                {
                    if (!SkipValue(d, ref p, elemType))
                        return false;
                    if (p >= d.Length) return false;
                }
                break;
            default:
                return false;
        }
        return p <= d.Length;
    }


    /// <summary>
    /// A selectable quantization option for a GGUF repo (mirrors Go's
    /// SelectableItem used in the analyze table).
    /// </summary>
    public record QuantizationOption(
        string Category,
        long SizeBytes,
        long RamBytes,
        int Quality,
        string Filter)
    {
        public string Stars => new string('\u2605', Quality) + new string('\u2606', 5 - Quality);
    }

    /// <summary>
    /// Builds the quantization table from the repo's GGUF files. Category is
    /// parsed from the file name (e.g. Q5_K_M); RAM is estimated as 2x the file
    /// size; quality stars follow a fixed ranking like the Go original.
    /// </summary>
    public static List<QuantizationOption> BuildQuantizationTable(IEnumerable<(string Path, long Size)> ggufFiles)
    {
        var result = new List<QuantizationOption>();
        foreach (var (path, size) in ggufFiles)
        {
            var cat = DetectQuantization(path);
            result.Add(new QuantizationOption(cat, size, size * 2, QualityFor(cat), cat.ToLowerInvariant()));
        }
        return result;
    }

    /// <summary>
    /// Detects the quantization category from a file name (e.g. "q5_k_m" -> "Q5_K_M").
    /// </summary>
    public static string DetectQuantization(string fileName)
    {
        var name = Path.GetFileName(fileName);
        var m = System.Text.RegularExpressions.Regex.Match(name,
            @"(?i)(?:[-_.])((?:Q|IQ)\d+(?:_[A-Z0-9]+)*|FP16|FP32|F16|F32|BF16)(?:[-_.])");
        if (m.Success)
        {
            var cat = m.Groups[1].Value.ToUpperInvariant();
            return cat switch { "FP16" => "F16", "FP32" => "F32", _ => cat };
        }
        return "Unknown";
    }

    /// <summary>
    /// Quality ranking (1-5 stars) for a quantization category.
    /// </summary>
    public static int QualityFor(string category)
    {
        var c = category.ToUpperInvariant();
        if (c.StartsWith("IQ") || c.StartsWith("Q2")) return 1;
        if (c.StartsWith("Q3")) return 2;
        if (c.StartsWith("Q4_0") || c.StartsWith("Q4_1")) return 3;
        if (c.StartsWith("Q4")) return 4;
        if (c.StartsWith("Q5") || c.StartsWith("Q6") || c.StartsWith("Q8") || c.StartsWith("F16") || c.StartsWith("F32") || c.StartsWith("BF16")) return 5;
        return 3; // Unknown
    }
}
