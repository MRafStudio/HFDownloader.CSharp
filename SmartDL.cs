// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace HFDownloader.CSharp;

/// <summary>
/// SmartDL provides smart format detection and extraction for ML models.
/// Supports GGUF, transformers, diffusers, LoRA formats.
/// </summary>
public static class SmartDL
{
    /// <summary>
    /// Detects the format of a downloaded file and extracts relevant metadata.
    /// </summary>
    public static FormatInfo DetectFormat(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"File not found: {filePath}");

        var fileInfo = new FileInfo(filePath);
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var fileName = Path.GetFileNameWithoutExtension(filePath).ToLowerInvariant();

        // Check GGUF format
        if (ext == ".gguf" || IsGgufFile(filePath))
            return new FormatInfo("gguf", "GGUF Format", GetGgufInfo(filePath));

        // Check transformers format
        if (IsTransformersModel(filePath))
            return new FormatInfo("transformers", "HuggingFace Transformers", GetTransformersInfo(filePath));

        // Check diffusers format
        if (IsDiffusersModel(filePath))
            return new FormatInfo("diffusers", "HuggingFace Diffusers", GetDiffusersInfo(filePath));

        // Check LoRA format
        if (IsLoRAFile(filePath))
            return new FormatInfo("lora", "LoRA Adapter", GetLoRAInfo(filePath));

        return new FormatInfo("unknown", "Unknown Format", null);
    }

    /// <summary>
    /// Checks if a file is in GGUF format by reading the magic header.
    /// </summary>
    private static bool IsGgufFile(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            var header = new byte[4];
            if (fs.Read(header, 0, 4) != 4)
                return false;

            // GGUF magic: "GGUF"
            return header[0] == 0x47 && header[1] == 0x47 && header[2] == 0x55 && header[3] == 0x46;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Parses GGUF file metadata.
    /// </summary>
    private static object? GetGgufInfo(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            var header = new byte[4];
            fs.Read(header, 0, 4); // Skip "GGUF"

            // Read version
            var versionBytes = new byte[4];
            fs.Read(versionBytes, 0, 4);
            var version = BinaryPrimitives.ReadInt32LittleEndian(versionBytes);

            // Read tensor count and metadata kv count
            var tensorCountBytes = new byte[8];
            fs.Read(tensorCountBytes, 0, 8);
            var tensorCount = BinaryPrimitives.ReadInt64LittleEndian(tensorCountBytes);

            var metadataKvCountBytes = new byte[8];
            fs.Read(metadataKvCountBytes, 0, 8);
            var metadataKvCount = BinaryPrimitives.ReadInt64LittleEndian(metadataKvCountBytes);

            return new
            {
                Version = version,
                TensorCount = tensorCount,
                MetadataKvCount = metadataKvCount
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Checks if a directory contains a transformers model.
    /// </summary>
    private static bool IsTransformersModel(string dirPath)
    {
        var modelFile = Path.Combine(dirPath, "model.safetensors");
        var config = Path.Combine(dirPath, "config.json");
        var pytorch = Path.Combine(dirPath, "pytorch_model.bin");

        return File.Exists(modelFile) || (File.Exists(config) && File.Exists(pytorch));
    }

    /// <summary>
    /// Gets transformers model info.
    /// </summary>
    private static object? GetTransformersInfo(string dirPath)
    {
        var configPath = Path.Combine(dirPath, "config.json");
        if (!File.Exists(configPath))
            return null;

        try
        {
            var config = JsonSerializer.Deserialize<System.Text.Json.JsonDocument>(File.ReadAllText(configPath));
            var modelType = config?.RootElement.GetProperty("model_type").GetString();
            var arch = config?.RootElement.GetProperty("architectures").GetString();

            return new
            {
                ModelType = modelType,
                Architectures = arch
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Checks if a directory contains a diffusers model.
    /// </summary>
    private static bool IsDiffusersModel(string dirPath)
    {
        var scheduler = Path.Combine(dirPath, "scheduler", "scheduler_config.json");
        var diffusionModel = Path.Combine(dirPath, "unet", "diffusion_pytorch_model.bin");
        var textEncoder = Path.Combine(dirPath, "text_encoder", "pytorch_model.bin");

        return File.Exists(scheduler) || File.Exists(diffusionModel) || File.Exists(textEncoder);
    }

    /// <summary>
    /// Gets diffusers model info.
    /// </summary>
    private static object? GetDiffusersInfo(string dirPath)
    {
        var schedulerPath = Path.Combine(dirPath, "scheduler", "scheduler_config.json");
        if (!File.Exists(schedulerPath))
            return null;

        try
        {
            var scheduler = JsonSerializer.Deserialize<System.Text.Json.JsonDocument>(File.ReadAllText(schedulerPath));
            return new
            {
                SchedulerType = scheduler?.RootElement.GetProperty("scheduler_type").GetString()
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Checks if a file is a LoRA adapter.
    /// </summary>
    private static bool IsLoRAFile(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var fileName = Path.GetFileNameWithoutExtension(filePath).ToLowerInvariant();

        // LoRA files often contain "lora" in the name or are .safetensors
        return ext == ".safetensors" && fileName.Contains("lora", StringComparison.OrdinalIgnoreCase) ||
               ext == ".bin" && fileName.Contains("lora", StringComparison.OrdinalIgnoreCase) ||
               ext == ".pt" && fileName.Contains("lora", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets LoRA adapter info.
    /// </summary>
    private static object? GetLoRAInfo(string filePath)
    {
        var fileInfo = new FileInfo(filePath);
        return new
        {
            FileSize = fileInfo.Length,
            Format = Path.GetExtension(filePath)
        };
    }

    /// <summary>
    /// FormatInfo contains information about a detected model format.
    /// </summary>
    public record FormatInfo(
        string Format,
        string Description,
        object? Metadata
    );
}
