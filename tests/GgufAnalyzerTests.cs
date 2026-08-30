using System.Buffers.Binary;
using System.Text;
using HFDownloader.CSharp;

namespace HFDownloader.Tests;

/// <summary>
/// Tests for the GGUF header parser and repo type detection added to replace
/// the previous "coming soon" analyze stub.
/// </summary>
public class GgufAnalyzerTests
{
    private static byte[] BuildGgufHeader()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); w.Write(b); }
        void U64(ulong v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, v); w.Write(b); }
        void I64(long v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b, v); w.Write(b); }
        void I32(int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); w.Write(b); }
        void Str(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            U64((ulong)bytes.Length);
            w.Write(bytes);
        }

        U32(0x46554747); // GGUF magic
        U32(3);          // version
        U64(1);          // tensor_count
        U64(5);          // kv_count

        Str("general.architecture"); U32(8); Str("llama");
        Str("general.name");         U32(8); Str("TinyRandom");
        Str("general.parameter_count"); U32(11); I64(250_000_000);
        Str("general.file_type");    U32(5); I32(1); // F16
        // context_length is uint32 in real llama.cpp files — must still parse
        Str("llama.context_length"); U32(4); U32(2048);

        w.Flush();
        return ms.ToArray();
    }

    [Fact]
    public void ParseHeader_ReadsCoreMetadata()
    {
        var info = GgufAnalyzer.ParseHeader(BuildGgufHeader());
        Assert.NotNull(info);
        Assert.Equal("llama", info!.Architecture);
        Assert.Equal("TinyRandom", info.Name);
        Assert.Equal(250_000_000, info.ParameterCount);
        Assert.Equal(1, info.FileType);
        Assert.Equal(2048, info.ContextLength);
        Assert.Equal(3u, info.Version);
        Assert.Equal(1ul, info.TensorCount);
    }

    [Fact]
    public void ParseHeader_RejectsNonGguf()
    {
        var junk = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        Assert.Null(GgufAnalyzer.ParseHeader(junk));
    }

    [Fact]
    public void ParseHeader_EmptyData_ReturnsNull()
    {
        Assert.Null(GgufAnalyzer.ParseHeader(Array.Empty<byte>()));
    }

    [Fact]
    public void EstimateRam_F16_IsParamsTimesTwo()
    {
        var info = GgufAnalyzer.ParseHeader(BuildGgufHeader());
        Assert.Equal(500_000_000.0, GgufAnalyzer.EstimateRam(info!));
    }

    [Fact]
    public void BytesPerParam_CommonTypes()
    {
        Assert.Equal(4.0, GgufAnalyzer.BytesPerParam(0));    // F32
        Assert.Equal(2.0, GgufAnalyzer.BytesPerParam(1));    // F16
        Assert.Equal(2.0, GgufAnalyzer.BytesPerParam(27));   // BF16
        Assert.Equal(0.5625, GgufAnalyzer.BytesPerParam(2)); // Q4_0
        Assert.Equal(0.5625, GgufAnalyzer.BytesPerParam(20));// IQ4_NL
    }

    [Fact]
    public void DetectType_Gguf()
    {
        Assert.Equal(GgufAnalyzer.RepoType.Gguf, GgufAnalyzer.DetectType(new[] { "model.Q4_K_M.gguf", "config.json" }));
    }

    [Fact]
    public void DetectType_Transformers()
    {
        Assert.Equal(GgufAnalyzer.RepoType.Transformers, GgufAnalyzer.DetectType(new[] { "config.json", "model.safetensors" }));
        Assert.Equal(GgufAnalyzer.RepoType.Transformers, GgufAnalyzer.DetectType(new[] { "config.json", "pytorch_model.bin" }));
    }

    [Fact]
    public void DetectType_Diffusers_Lora_Dataset()
    {
        Assert.Equal(GgufAnalyzer.RepoType.Diffusers, GgufAnalyzer.DetectType(new[] { "model_index.json", "unet/model.safetensors" }));
        Assert.Equal(GgufAnalyzer.RepoType.Lora, GgufAnalyzer.DetectType(new[] { "adapter_config.json", "adapter_model.safetensors" }));
        Assert.Equal(GgufAnalyzer.RepoType.Dataset, GgufAnalyzer.DetectType(new[] { "train.jsonl", "test.jsonl" }));
    }

    [Fact]
    public void DetectType_Unknown()
    {
        Assert.Equal(GgufAnalyzer.RepoType.Unknown, GgufAnalyzer.DetectType(new[] { "README.md", "data.bin" }));
    }

    [Fact]
    public void ParseSizeLabel_Variants()
    {
        Assert.Equal(630_000_000, GgufAnalyzer.ParseSizeLabel("630M"));
        Assert.Equal(7_000_000_000, GgufAnalyzer.ParseSizeLabel("7B"));
        Assert.Equal(13_500_000_000, GgufAnalyzer.ParseSizeLabel("13.5B"));
        Assert.Equal(1_000, GgufAnalyzer.ParseSizeLabel("1K"));
        Assert.Equal(0, GgufAnalyzer.ParseSizeLabel("garbage"));
    }

    [Fact]
    public void ParseHeader_SkipArrayValues_DoesNotCrash()
    {
        // header with an array KV (e.g. tokenizer.ggml.tokens) after known keys
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); w.Write(b); }
        void U64(ulong v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, v); w.Write(b); }
        void Str(string s) { var bytes = Encoding.UTF8.GetBytes(s); U64((ulong)bytes.Length); w.Write(bytes); }

        U32(0x46554747); U32(3); U64(0); U64(2);
        Str("general.architecture"); U32(8); Str("gpt2");
        Str("tokenizer.ggml.tokens"); U32(9); U32(8); U64(3); Str("a"); Str("b"); Str("c");
        w.Flush();
        var data = ms.ToArray();

        var info = GgufAnalyzer.ParseHeader(data);
        Assert.NotNull(info);
        Assert.Equal("gpt2", info!.Architecture);
    }


    [Fact]
    public void BuildQuantizationTable_DetectsCategoryAndRam()
    {
        var table = GgufAnalyzer.BuildQuantizationTable(new[]
        {
            ("models/qwen2.5-0.5b-instruct-q4_k_m.gguf", 100L * 1024 * 1024),
            ("models/qwen2.5-0.5b-instruct-fp16.gguf", 900L * 1024 * 1024),
            ("models/weird-name.gguf", 50L * 1024),
        });
        Assert.Equal(3, table.Count);
        var q4 = table[0];
        Assert.Equal("Q4_K_M", q4.Category);
        Assert.Equal(200L * 1024 * 1024, q4.RamBytes); // size * 2
        Assert.Equal("q4_k_m", q4.Filter);
        Assert.Equal(4, q4.Quality);
        var fp16 = table[1];
        Assert.Equal("F16", fp16.Category);
        Assert.Equal(5, fp16.Quality);
        var unknown = table[2];
        Assert.Equal("Unknown", unknown.Category);
        Assert.Equal(3, unknown.Quality);
        Assert.Equal(4, q4.Stars.Count(c => c == '★'));
        Assert.Equal(5, fp16.Stars.Count(c => c == '★'));
    }

    [Fact]
    public void BuildQuantizationTable_EmptyInput_ReturnsEmpty()
    {
        var table = GgufAnalyzer.BuildQuantizationTable(Array.Empty<(string, long)>());
        Assert.Empty(table);
    }

}
