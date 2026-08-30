using HFDownloader.CSharp;

namespace HFDownloader.Tests;

/// <summary>
/// Tests for REST plan/download request parsing (bug: the plan API used to drop
/// filters/excludes and never returned the file list).
/// </summary>
public class PlanApiTests
{
    [Fact]
    public void ParsePlanJob_BasicRepo()
    {
        var job = Server.ParsePlanJob("{\"repo\": \"TheBloke/Mistral-7B-Instruct-v0.2-GGUF\"}", out var err);
        Assert.Null(err);
        Assert.NotNull(job);
        Assert.Equal("TheBloke/Mistral-7B-Instruct-v0.2-GGUF", job!.Repo);
        Assert.Equal("main", job.Revision);
        Assert.False(job.IsDataset);
        Assert.Null(job.Filters);
        Assert.Null(job.Excludes);
        Assert.False(job.ExactMatch);
    }

    [Fact]
    public void ParsePlanJob_WithFilters()
    {
        var job = Server.ParsePlanJob("{\"repo\": \"o/r\", \"filters\": [\"q4_k_m\", \"f16\"]}", out var err);
        Assert.Null(err);
        Assert.NotNull(job);
        Assert.Equal(new[] { "q4_k_m", "f16" }, job!.Filters);
    }

    [Fact]
    public void ParsePlanJob_WithExcludes()
    {
        var job = Server.ParsePlanJob("{\"repo\": \"o/r\", \"exclude\": [\"onnx\", \"*.md\"]}", out var err);
        Assert.Null(err);
        Assert.Equal(new[] { "onnx", "*.md" }, job!.Excludes);
    }

    [Fact]
    public void ParsePlanJob_WithExactMatch()
    {
        var job = Server.ParsePlanJob("{\"repo\": \"o/r\", \"filters\": [\"q4_k_m\"], \"exactMatch\": true}", out var err);
        Assert.Null(err);
        Assert.True(job!.ExactMatch);
    }

    [Fact]
    public void ParsePlanJob_Dataset()
    {
        var job = Server.ParsePlanJob("{\"repo\": \"o/dataset\", \"type\": \"dataset\"}", out var err);
        Assert.Null(err);
        Assert.True(job!.IsDataset);
    }

    [Fact]
    public void ParsePlanJob_Revision()
    {
        var job = Server.ParsePlanJob("{\"repo\": \"o/r\", \"revision\": \"dev\"}", out var err);
        Assert.Null(err);
        Assert.Equal("dev", job!.Revision);
    }

    [Fact]
    public void ParsePlanJob_EmptyBody_ReturnsError()
    {
        var job = Server.ParsePlanJob(null, out var err);
        Assert.Null(job);
        Assert.Equal("body required", err);
    }

    [Fact]
    public void ParsePlanJob_NoRepo_ReturnsError()
    {
        var job = Server.ParsePlanJob("{\"filters\": [\"x\"]}", out var err);
        Assert.Null(job);
        Assert.Equal("repo required", err);
    }

    [Fact]
    public void ParsePlanJob_InvalidJson_ReturnsError()
    {
        var job = Server.ParsePlanJob("not json", out var err);
        Assert.Null(job);
        Assert.NotNull(err);
    }

    [Fact]
    public void ParsePlanJob_FilterAlias_Filter()
    {
        var job = Server.ParsePlanJob("{\"repo\": \"o/r\", \"filter\": [\"q8_0\"]}", out var err);
        Assert.Null(err);
        Assert.Equal(new[] { "q8_0" }, job!.Filters);
    }
}
