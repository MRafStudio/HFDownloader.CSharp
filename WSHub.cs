// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace HFDownloader.CSharp;

/// <summary>
/// WebSocket message types for the server-client protocol.
/// </summary>
public enum WsMessageType
{
    Init,
    JobProgress,
    JobCreated,
    JobComplete,
    JobFailed,
    JobCancelled,
    JobPaused,
    JobResumed,
    Error,
    Ping,
    Pong,
    Health,
    SettingsUpdated,
}

/// <summary>
/// Represents a WebSocket message sent to clients.
/// </summary>
public class WsMessage
{
    public WsMessageType Type { get; set; }
    public string? Data { get; set; }
    public Dictionary<string, object?>? Payload { get; set; }

    public string ToJson()
    {
        var obj = new Dictionary<string, object?>
        {
            ["type"] = Type.ToString().ToLower(),
        };
        if (Data != null) obj["data"] = Data;
        if (Payload != null) obj["payload"] = Payload;
        return JsonSerializer.Serialize(obj);
    }

    public static WsMessage JobProgress(ServerJob job) =>
        new() { Type = WsMessageType.JobProgress, Payload = job.ToDictionary() };

    public static WsMessage JobCreated(ServerJob job) =>
        new() { Type = WsMessageType.JobCreated, Payload = job.ToDictionary() };

    public static WsMessage Init(string version, int activeJobs, int totalJobs) =>
        new()
        {
            Type = WsMessageType.Init,
            Payload = new Dictionary<string, object?>
            {
                ["version"] = version,
                ["active_jobs"] = activeJobs,
                ["total_jobs"] = totalJobs,
                ["server_time"] = DateTime.UtcNow.ToString("o"),
            },
        };
}

/// <summary>
/// WebSocket Hub for managing client connections and broadcasting messages.
/// Uses raw TCP streams instead of abstract WebSocket class.
/// </summary>
public class WSHub
{
    private readonly ConcurrentDictionary<string, TcpClient> _clients = new();
    private readonly ConcurrentDictionary<string, HashSet<string>> _jobSubscriptions = new();
    private readonly ServerConfig _config;
    private readonly CancellationTokenSource _cts = new();
    private Task? _broadcastTask;
    private readonly Queue<(string clientId, WsMessage message)> _messageQueue = new();
    private readonly object _queueLock = new();

    public WSHub(ServerConfig config) { _config = config; }

    public void Start() { _broadcastTask = Task.Run(ProcessQueue); }

    public void Stop()
    {
        _cts.Cancel();
        foreach (var client in _clients.Values)
            try { client.Close(); } catch { }
        _clients.Clear();
        _jobSubscriptions.Clear();
        _cts.Dispose();
    }

    public string RegisterClient(TcpClient webSocket)
    {
        var clientId = Guid.NewGuid().ToString("N")[..8];
        _clients[clientId] = webSocket;
        var initMsg = WsMessage.Init(_config.Version, 0, 0);
        SendToClient(clientId, initMsg);
        return clientId;
    }

    public void UnregisterClient(string clientId)
    {
        if (_clients.TryRemove(clientId, out var client))
            try { client.Close(); } catch { }
        foreach (var kvp in _jobSubscriptions)
        {
            kvp.Value.Remove(clientId);
            if (kvp.Value.Count == 0) _jobSubscriptions.TryRemove(kvp.Key, out _);
        }
    }

    public void SubscribeToJob(string clientId, string jobId)
    {
        _jobSubscriptions.GetOrAdd(jobId, _ => new HashSet<string>()).Add(clientId);
    }

    public void UnsubscribeFromJob(string clientId, string jobId)
    {
        if (_jobSubscriptions.TryGetValue(jobId, out var subs))
        {
            subs.Remove(clientId);
            if (subs.Count == 0) _jobSubscriptions.TryRemove(jobId, out _);
        }
    }

    public void NotifyJobProgress(ServerJob job)
    {
        if (_jobSubscriptions.TryGetValue(job.Id, out var subscribers))
        {
            var msg = WsMessage.JobProgress(job);
            foreach (var clientId in subscribers) EnqueueMessage(clientId, msg);
        }
    }

    public void Broadcast(WsMessage message)
    {
        foreach (var clientId in _clients.Keys.ToList()) EnqueueMessage(clientId, message);
    }

    public void SendToClient(string clientId, WsMessage message) { EnqueueMessage(clientId, message); }

    private void EnqueueMessage(string clientId, WsMessage message)
    {
        lock (_queueLock) { _messageQueue.Enqueue((clientId, message)); }
    }

    private async Task ProcessQueue()
    {
        var debounceTimers = new Dictionary<string, List<WsMessage>>();
        const int debounceMs = 100;

        while (!_cts.IsCancellationRequested)
        {
            await Task.Delay(debounceMs, _cts.Token);
            List<(string clientId, WsMessage message)> batch;
            lock (_queueLock)
            {
                batch = _messageQueue.ToList();
                _messageQueue.Clear();
            }

            foreach (var (clientId, message) in batch)
            {
                if (!_clients.TryGetValue(clientId, out var client)) continue;
                try
                {
                    var json = message.ToJson();
                    var text = Encoding.UTF8.GetBytes(json);
                    // Server frames are NEVER masked (only clients mask per RFC 6455)
                    var frame = new List<byte> { (byte)(0x80 | 0x01) }; // FIN + text
                    if (text.Length <= 125)
                    {
                        frame.Add((byte)text.Length);
                    }
                    else if (text.Length <= 0xFFFF)
                    {
                        frame.Add(126);
                        frame.Add((byte)(text.Length >> 8));
                        frame.Add((byte)(text.Length & 0xFF));
                    }
                    else
                    {
                        frame.Add(127);
                        var len = (ulong)text.Length;
                        for (var i = 7; i >= 0; i--)
                            frame.Add((byte)((len >> (i * 8)) & 0xFF));
                    }
                    frame.AddRange(text);
                    await client.GetStream().WriteAsync(frame.ToArray(), 0, frame.Count);
                }
                catch { _clients.TryRemove(clientId, out _); }
            }
        }
    }

    public int ConnectedClientCount => _clients.Count;
    public IEnumerable<string> ConnectedClientIds => _clients.Keys;
}
