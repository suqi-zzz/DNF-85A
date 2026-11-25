using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

// The SDK uses 32-bit pointers and global user/configuration state. A private
// worker per local connection keeps its ABI and lifetime outside the .NET host.
internal sealed class NativeDprotoSession(string directory, Func<NotificationType, byte[], Task> notify,
    CancellationToken connection) : IAsyncDisposable
{
    private enum Operation : byte { CheckDown = 1, Wrap, Unwrap, Callback, Antibot }
    private enum Reply : byte { Ready = 1, Plain, Listed, Data, Consumed, Rejected, NotifyDp, NotifyAntibot }
    private Process? _worker;
    private DirectoryInfo? _scratch;

    internal async Task Login(int channel, int account, uint version)
    {
        _scratch = Directory.CreateTempSubdirectory("native85-dproto-");
        string configs = _scratch.CreateSubdirectory("tss").FullName;
        foreach (string name in new[] { "dp_comm_config", "dp_comm_config_head", "dp_code_config" })
            File.Copy(Path.Combine(directory, "tss", name), Path.Combine(configs, name));
        var start = new ProcessStartInfo(Path.Combine(directory, "session.exe"))
        {
            WorkingDirectory = _scratch.FullName, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        foreach (string argument in new[] { Path.Combine(directory, "libantisvrimport.dll"),
            channel.ToString(CultureInfo.InvariantCulture), account.ToString(CultureInfo.InvariantCulture),
            version.ToString(CultureInfo.InvariantCulture) }) start.ArgumentList.Add(argument);
        _worker = Process.Start(start) ?? throw new IOException("无法启动原生 85A SDK。");
        var reply = await Exchange(null, 0, []);
        if (reply.Type != Reply.Ready) throw new InvalidDataException("原生 85A SDK 注册失败。");
    }

    internal async Task<byte[]?> Wrap(byte cls, ushort id, byte[] payload)
    {
        if (_worker == null) return null;
        var membership = await Exchange(Operation.CheckDown, id, []);
        if (membership.Type == Reply.Plain) return null;
        if (membership.Type != Reply.Listed) throw new InvalidDataException("SDK 下行名单查询失败。");
        byte[] inner = GameWire.FinalizePacket(cls, id, payload);
        var result = await Exchange(Operation.Wrap, inner.Length, inner);
        if (result.Type != Reply.Data || result.Body.Length == 0)
            throw new InvalidDataException($"SDK 无法封装下行包 {id}。");
        return result.Body;
    }

    internal async Task<byte[]?> Receive(CommandType type, byte[] body)
    {
        var op = type switch
        {
            CommandType.ENUM_CMDPACKET_DPROTO => Operation.Unwrap,
            CommandType.ENUM_CMDPACKET_DPROTO_CALLBACK => Operation.Callback,
            CommandType.ENUM_CMDPACKET_ANTIBOT => Operation.Antibot,
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
        var reader = new PacketReader(body);
        uint size = reader.U32();
        if (size > (op == Operation.Antibot ? ushort.MaxValue : 0x567))
            throw new InvalidDataException("原生 SDK 收包长度超限。");
        byte[] input = reader.Bytes((int)size);
        reader.EndWithCipherTail();
        var result = await Exchange(op, input.Length, input);
        if (result.Type is Reply.Consumed or Reply.Rejected) return null;
        if (op != Operation.Unwrap || result.Type != Reply.Data)
            throw new InvalidDataException("原生 SDK 回应类型无效。");
        return result.Body;
    }

    private async Task<(Reply Type, byte[] Body)> Exchange(Operation? op, int length, byte[] body)
    {
        var process = _worker ?? throw new InvalidOperationException("原生 SDK 会话未注册。");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(connection);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        using var cancel = deadline.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
        });
        byte[] header = new byte[5];
        if (op.HasValue)
        {
            header[0] = (byte)op.Value;
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1), length);
            var stdin = process.StandardInput.BaseStream;
            await stdin.WriteAsync(header, deadline.Token);
            if (body.Length != 0) await stdin.WriteAsync(body, deadline.Token);
            await stdin.FlushAsync(deadline.Token);
        }
        var stdout = process.StandardOutput.BaseStream;
        while (true)
        {
            await stdout.ReadExactlyAsync(header, deadline.Token);
            int size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
            if (size is < 0 or > ClientPacketHeader.MaximumLength + 500)
                throw new InvalidDataException("SDK 响应长度无效。");
            var buffer = new byte[size];
            await stdout.ReadExactlyAsync(buffer, deadline.Token);
            var reply = (Reply)header[0];
            if (reply is not (Reply.NotifyDp or Reply.NotifyAntibot)) return (reply, buffer);
            await notify(reply == Reply.NotifyDp ? NotificationType.ENUM_NOTIPACKET_DPROTO :
                NotificationType.ENUM_NOTIPACKET_ANTIBOT, buffer);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_worker == null) return;
            using var worker = _worker;
            worker.StandardInput.Close();
            try { await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (TimeoutException) { worker.Kill(); await worker.WaitForExitAsync(); }
        }
        finally
        {
            if (_scratch != null) await RemoveScratch(_scratch);
        }
    }

    private static async Task RemoveScratch(DirectoryInfo directory)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { directory.Delete(recursive: true); return; }
            catch (IOException error) when (OperatingSystem.IsWindows() && (error.HResult & 0xffff) is 32 or 33 && attempt < 6)
            {
                // On Windows the SDK log can still have a shared handle during session teardown.
                await Task.Delay(TimeSpan.FromMilliseconds(50 << attempt));
            }
        }
    }
}
