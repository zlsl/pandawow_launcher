using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Net.Sockets;
using System.Text;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Networking;

public enum LogonAuthResult
{
    Success,
    Challenge,
    UnknownAccount,
    IncorrectPassword,
    Banned,
    Suspended,
    VersionInvalid,
    VersionUpdate,
    AlreadyOnline,
    CredentialsUnavailable,
    InvalidProtocol,
    Timeout,
    ConnectionFailed,
    UnexpectedResponse
}

public sealed record LogonHealthResult(
    bool IsOnline,
    int? LatencyMs,
    string Host,
    int Port,
    LogonAuthResult AuthResult,
    string? ErrorMessage = null);

public sealed class LogonHealthService : IDisposable
{
    public const string DefaultHost = "logon.pandawow.me";
    public const int DefaultPort = 1119;
    public const ushort ClientBuild = 18414;
    public static readonly Version ClientVersion = new(5, 4, 8);

    private const string DefaultLocale = "ruRU";
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FullLoginTimeout = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<LogonHealthResult> CheckAsync(
        string? realmList,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var (host, port) = ParseHost(realmList);
            return await ProbeTcpAsync(host, port, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<LogonHealthResult> CheckLoginAsync(
        string? realmList,
        string login,
        string password,
        string? selectedRealm = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var (host, port) = ParseHost(realmList);
            return await ProbeBNetLoginAsync(
                host,
                port,
                login,
                password,
                selectedRealm,
                cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public static (string Host, int Port) ParseHost(string? realmList)
    {
        var value = string.IsNullOrWhiteSpace(realmList)
            ? DefaultHost
            : realmList.Trim();

        var colon = value.LastIndexOf(':');
        if (colon > 0
            && colon < value.Length - 1
            && int.TryParse(value.AsSpan(colon + 1), out var port)
            && port is > 0 and <= 65535)
        {
            return (value[..colon], port);
        }

        return (value, DefaultPort);
    }

    private static async Task<LogonHealthResult> ProbeTcpAsync(
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(ProbeTimeout);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, linked.Token);
            stopwatch.Stop();
            var latencyMs = (int)Math.Clamp(stopwatch.ElapsedMilliseconds, 0, int.MaxValue);
            return new LogonHealthResult(
                true,
                latencyMs,
                host,
                port,
                LogonAuthResult.Success,
                "Battle.net TCP endpoint accepted the connection.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return new LogonHealthResult(
                false,
                null,
                host,
                port,
                LogonAuthResult.Timeout,
                "Battle.net TCP probe timed out.");
        }
        catch (Exception error) when (
            error is SocketException
                or IOException
                or ObjectDisposedException)
        {
            stopwatch.Stop();
            LauncherLog.Warning(
                "LogonHealth",
                $"BNet TCP probe failed for {host}:{port}: {error.Message}");
            return new LogonHealthResult(
                false,
                null,
                host,
                port,
                LogonAuthResult.ConnectionFailed,
                error.Message);
        }
    }

    private static async Task<LogonHealthResult> ProbeBNetLoginAsync(
        string host,
        int port,
        string login,
        string password,
        string? selectedRealm,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(FullLoginTimeout);
        var token = linked.Token;
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, token);
            await using var stream = client.GetStream();

            await stream.WriteAsync(BuildLogonRequest3(login.Trim(), ClientBuild, DefaultLocale), token);
            await stream.FlushAsync(token);

            var proofRequest = await ReadBurstAsync(stream, token);
            if (proofRequest.Length == 0)
            {
                throw new IOException("Battle.net server closed the connection before proof request.");
            }

            var proofHeader = ReadHeader(new BitReader(proofRequest));
            if (proofHeader is not { Opcode: 2, Channel: 0 })
            {
                var logon = TryParseLogonResponse(proofRequest);
                if (logon is not null)
                {
                    return FinishLogonResult(stopwatch, host, port, logon, "initial response");
                }

                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.UnexpectedResponse,
                    $"Expected SMSG_PROOF_REQUEST, got opcode={proofHeader.Opcode}, channel={proofHeader.Channel}.");
            }

            var modules = ReadProofRequest(new BitReader(proofRequest));
            var passwordModule = modules.FirstOrDefault(module =>
                module.Data.Length >= 321 && module.Data[0] == 0);
            if (passwordModule is null)
            {
                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.InvalidProtocol,
                    $"Password challenge module was not found. Modules: {DescribeModules(modules)}.");
            }

            var proof = BNetSrpClient.CreatePasswordProof(login, password, passwordModule.Data);
            await stream.WriteAsync(BuildProofResponse(proof.PasswordProof), token);
            await stream.FlushAsync(token);

            var proofReply = await ReadBurstAsync(stream, token);
            if (proofReply.Length == 0)
            {
                throw new IOException("Battle.net server closed the connection after password proof.");
            }

            var stage = ParseProofStage(proofReply);
            if (!stage.PasswordAccepted)
            {
                var logon = TryParseLogonResponse(proofReply);
                if (logon is not null)
                {
                    return FinishLogonResult(stopwatch, host, port, logon, "password proof");
                }

                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.IncorrectPassword,
                    $"Password proof was not accepted. Modules: {DescribeModules(stage.Modules)}.");
            }

            if (stage.GameAccounts.Count > 0)
            {
                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.InvalidProtocol,
                    "Multiple game accounts returned; automatic selection is not implemented: "
                    + string.Join(", ", stage.GameAccounts));
            }

            if (!stage.HasRiskFingerprint)
            {
                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.InvalidProtocol,
                    $"RiskFingerprint module was not found. Modules: {DescribeModules(stage.Modules)}.");
            }

            await stream.WriteAsync(BuildProofResponse([1]), token);
            await stream.FlushAsync(token);

            var logonReply = await ReadBurstAsync(stream, token);
            if (logonReply.Length == 0)
            {
                throw new IOException("Battle.net server closed the connection after RiskFingerprint.");
            }

            var logonResult = ParseLogonResponse(logonReply);
            if (!logonResult.Success)
            {
                return FinishLogonResult(stopwatch, host, port, logonResult, "logon response");
            }

            var clientToServerKey = BNetCrypto.DeriveClientToServerKey(proof.SessionKey);
            var serverToClientKey = BNetCrypto.DeriveServerToClientKey(proof.SessionKey);
            var encryptor = new Rc4Stream(clientToServerKey);
            var decryptor = new Rc4Stream(serverToClientKey);

            await stream.WriteAsync(BuildHeaderOnlyPacket(opcode: 5, channel: 1), token);
            await stream.FlushAsync(token);
            await Task.Delay(100, token);

            var ping = BuildHeaderOnlyPacket(opcode: 0, channel: 1);
            encryptor.ProcessInPlace(ping);
            await stream.WriteAsync(ping, token);
            await stream.FlushAsync(token);

            var encryptedPong = await ReadBurstAsync(stream, token);
            if (encryptedPong.Length == 0)
            {
                throw new IOException("Battle.net server closed the connection after encrypted ping.");
            }

            decryptor.ProcessInPlace(encryptedPong);
            var pongHeader = ReadHeader(new BitReader(encryptedPong));
            if (pongHeader is not { Opcode: 0, Channel: 1 })
            {
                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.UnexpectedResponse,
                    $"Expected encrypted PONG, got opcode={pongHeader.Opcode}, channel={pongHeader.Channel}.");
            }

            var realmSubscribe = BuildHeaderOnlyPacket(opcode: 0, channel: 2);
            encryptor.ProcessInPlace(realmSubscribe);
            await stream.WriteAsync(realmSubscribe, token);
            await stream.FlushAsync(token);

            var realmReply = await ReadBurstAsync(stream, token);
            if (realmReply.Length == 0)
            {
                throw new IOException("Battle.net server closed the connection while requesting realm list.");
            }

            decryptor.ProcessInPlace(realmReply);
            var realms = ParseRealmList(realmReply);
            if (realms.Realms.Count == 0)
            {
                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.UnexpectedResponse,
                    "Battle.net login succeeded, but the realm list is empty.");
            }

            var realm = SelectRealm(realms.Realms, selectedRealm);
            if (realm is null)
            {
                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.UnexpectedResponse,
                    $"Selected realm '{selectedRealm}' was not found in BNet realm list: "
                    + string.Join(", ", realms.Realms.Select(x => x.Name)));
            }

            var clientSeed = BinaryPrimitives.ReadUInt32LittleEndian(RandomNumberGenerator.GetBytes(4));
            var join = BuildRealmJoinRequest(realm, clientSeed);
            encryptor.ProcessInPlace(join);
            await stream.WriteAsync(join, token);
            await stream.FlushAsync(token);

            var joinReply = await ReadBurstAsync(stream, token);
            if (joinReply.Length == 0)
            {
                throw new IOException("Battle.net server closed the connection while joining realm.");
            }

            decryptor.ProcessInPlace(joinReply);
            var joinResult = ParseRealmJoinResponse(joinReply);
            if (!joinResult.Success)
            {
                return Fail(
                    stopwatch,
                    host,
                    port,
                    LogonAuthResult.UnexpectedResponse,
                    $"Realm join failed with response code {joinResult.ResponseCode}.");
            }

            stopwatch.Stop();
            var latencyMs = (int)Math.Clamp(stopwatch.ElapsedMilliseconds, 0, int.MaxValue);
            var endpoint = joinResult.IPv4Endpoints.FirstOrDefault()
                           ?? joinResult.IPv6Endpoints.FirstOrDefault()
                           ?? "<no world endpoint>";
            return new LogonHealthResult(
                true,
                latencyMs,
                host,
                port,
                LogonAuthResult.Success,
                $"BNet login OK. Account={logonResult.GameAccountName}; realms={realms.Realms.Count}; "
                + $"joined={realm.Name}; world={endpoint}.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return new LogonHealthResult(
                false,
                null,
                host,
                port,
                LogonAuthResult.Timeout,
                "Battle.net full login probe timed out.");
        }
        catch (Exception error) when (
            error is SocketException
                or IOException
                or EndOfStreamException
                or ObjectDisposedException
                or CryptographicException
                or ArgumentException
                or OperationCanceledException)
        {
            stopwatch.Stop();
            LauncherLog.Warning(
                "LogonHealth",
                $"BNet login probe failed for {host}:{port}: {error.Message}");
            return new LogonHealthResult(
                false,
                null,
                host,
                port,
                error is SocketException or ObjectDisposedException
                    ? LogonAuthResult.ConnectionFailed
                    : LogonAuthResult.InvalidProtocol,
                error.Message);
        }
    }

    private static LogonHealthResult FinishLogonResult(
        Stopwatch stopwatch,
        string host,
        int port,
        BNetLogonResult logon,
        string stage)
    {
        if (logon.Success)
        {
            stopwatch.Stop();
            return new LogonHealthResult(
                true,
                (int)Math.Clamp(stopwatch.ElapsedMilliseconds, 0, int.MaxValue),
                host,
                port,
                LogonAuthResult.Success,
                $"BNet login OK at {stage}. Account={logon.GameAccountName}.");
        }

        return Fail(
            stopwatch,
            host,
            port,
            MapBNetAuthError(logon.AuthError),
            $"BNet login failed at {stage}: result={logon.ResultKind}, authError={logon.AuthError}, wait={logon.Wait}.");
    }

    private static LogonHealthResult Fail(
        Stopwatch stopwatch,
        string host,
        int port,
        LogonAuthResult result,
        string message)
    {
        stopwatch.Stop();
        var latencyMs = (int)Math.Clamp(stopwatch.ElapsedMilliseconds, 0, int.MaxValue);
        return new LogonHealthResult(false, latencyMs, host, port, result, message);
    }

    private static LogonAuthResult MapBNetAuthError(int authError) =>
        authError switch
        {
            3 => LogonAuthResult.Banned,
            4 => LogonAuthResult.UnknownAccount,
            5 => LogonAuthResult.IncorrectPassword,
            6 => LogonAuthResult.AlreadyOnline,
            9 => LogonAuthResult.VersionInvalid,
            10 => LogonAuthResult.VersionUpdate,
            12 => LogonAuthResult.Suspended,
            _ => LogonAuthResult.InvalidProtocol
        };

    private static async Task<byte[]> ReadBurstAsync(
        NetworkStream stream,
        CancellationToken cancellationToken)
    {
        var first = new byte[4096];
        var read = await stream.ReadAsync(first, cancellationToken);
        if (read == 0)
        {
            return [];
        }

        using var memory = new MemoryStream();
        memory.Write(first, 0, read);

        while (stream.DataAvailable)
        {
            read = await stream.ReadAsync(first, cancellationToken);
            if (read == 0)
            {
                break;
            }

            memory.Write(first, 0, read);
        }

        return memory.ToArray();
    }

    private static byte[] BuildLogonRequest3(string email, int build, string locale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var emailByteLength = Encoding.UTF8.GetByteCount(email);
        var encodedEmailLength = emailByteLength - 3;
        if (encodedEmailLength is < 0 or > 0x1FF)
        {
            throw new ArgumentOutOfRangeException(
                nameof(email),
                "Login UTF-8 length must fit the protocol's 9-bit length field with bias 3.");
        }

        var w = new BitWriter();
        WriteHeader(w, opcode: 9, channel: 0);
        w.WriteFourCC("WoW");
        w.WriteFourCC("Wn64");
        w.WriteFourCC(locale);

        Component[] components =
        [
            new("WoW", "Wn64", 18414),
            new("WoW", "base", 18273),
            new("WoW", "deDE", 18414),
            new("WoW", "enGB", 18414),
            new("WoW", "enUS", 18414),
            new("WoW", "esES", 18414),
            new("WoW", "frFR", 18414),
            new("WoW", "ruRU", 18273),
            new("WoW", "ptBR", 18414),
            new("WoW", "itIT", 18414),
            new("Bnet", "Wn64", 37165)
        ];

        w.WriteBits((ulong)components.Length, 6);
        foreach (var component in components)
        {
            w.WriteFourCC(component.Program);
            w.WriteFourCC(component.Platform);
            w.WriteBits((uint)component.Build, 32);
        }

        w.WriteBits(1, 1);
        w.WriteString(email, lengthBits: 9, lengthBias: 3);
        w.WriteBits(0, 64);
        return w.ToArray();
    }

    private static byte[] BuildHeaderOnlyPacket(int opcode, int channel)
    {
        var w = new BitWriter();
        WriteHeader(w, opcode, channel);
        return w.ToArray();
    }

    private static byte[] BuildProofResponse(ReadOnlySpan<byte> proof)
    {
        var w = new BitWriter();
        WriteHeader(w, opcode: 2, channel: 0);
        w.WriteBits(1, 3);
        w.WriteBits((ulong)proof.Length, 10);
        w.WriteBytes(proof);
        return w.ToArray();
    }

    private static void WriteHeader(BitWriter w, int opcode, int channel)
    {
        w.WriteBits((ulong)opcode, 6);
        w.WriteBits(1, 1);
        w.WriteBits((ulong)channel, 4);
    }

    private static PacketHeader ReadHeader(BitReader r)
    {
        var opcode = (int)r.ReadBits(6);
        var hasChannel = r.ReadBits(1) != 0;
        var channel = hasChannel ? (int)r.ReadBits(4) : 0;
        return new PacketHeader(opcode, channel);
    }

    private static List<AuthModule> ReadProofRequest(BitReader r)
    {
        _ = ReadHeader(r);
        var count = (int)r.ReadBits(3);
        var modules = new List<AuthModule>(count);

        for (var i = 0; i < count; i++)
        {
            var type = Encoding.ASCII.GetString(r.ReadBytes(4));
            var region = Encoding.ASCII.GetString(r.ReadBytes(4));
            var id = r.ReadBytes(32);
            var size = (int)r.ReadBits(10);
            var data = r.ReadBytes(size);
            modules.Add(new AuthModule(type, region, id, data));
        }

        return modules;
    }

    private static ProofStageResult ParseProofStage(byte[] data)
    {
        var r = new BitReader(data);
        var header = ReadHeader(r);
        var result = new ProofStageResult();
        if (header is not { Opcode: 2, Channel: 0 })
        {
            return result;
        }

        var count = (int)r.ReadBits(3);
        for (var i = 0; i < count; i++)
        {
            var module = new AuthModule(
                Encoding.ASCII.GetString(r.ReadBytes(4)),
                Encoding.ASCII.GetString(r.ReadBytes(4)),
                r.ReadBytes(32),
                r.ReadBytes((int)r.ReadBits(10)));
            result.Modules.Add(module);

            var state = module.Data.Length > 0 ? module.Data[0] : -1;
            if (module.Data.Length == 161 && state == 3)
            {
                result.PasswordAccepted = true;
                continue;
            }

            if (module.Data.Length == 0)
            {
                result.HasRiskFingerprint = true;
                continue;
            }

            if (state == 0 && module.Data.Length >= 2)
            {
                TryReadGameAccounts(module.Data, result.GameAccounts);
            }
        }

        return result;
    }

    private static void TryReadGameAccounts(byte[] data, List<string> gameAccounts)
    {
        try
        {
            var r = new BitReader(data);
            var selectState = (int)r.ReadBits(8);
            var count = (int)r.ReadBits(8);
            if (selectState != 0 || count is <= 0 or >= 64)
            {
                return;
            }

            for (var i = 0; i < count; i++)
            {
                _ = r.ReadBits(8);
                gameAccounts.Add(r.ReadString(8));
            }
        }
        catch (Exception)
        {
            // Keep the original protocol error path; this is diagnostic detail only.
        }
    }

    private static BNetLogonResult? TryParseLogonResponse(byte[] data)
    {
        try
        {
            return ParseLogonResponse(data);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static BNetLogonResult ParseLogonResponse(byte[] data)
    {
        var r = new BitReader(data);
        var header = ReadHeader(r);
        if (header is not { Opcode: 0, Channel: 0 })
        {
            throw new InvalidDataException(
                $"Expected SMSG_LOGON_RESPONSE, got opcode={header.Opcode}, channel={header.Channel}.");
        }

        var failed = r.ReadBits(1) != 0;
        if (failed)
        {
            var hasModule = r.ReadBits(1) != 0;
            if (hasModule)
            {
                _ = r.ReadBytes(4);
                _ = r.ReadBytes(4);
                _ = r.ReadBytes(32);
            }

            var resultKind = (int)r.ReadBits(2);
            var authError = 0;
            var wait = 0;
            if (resultKind == 1)
            {
                authError = (int)r.ReadBits(16);
                var rawWait = (uint)r.ReadBits(32);
                wait = unchecked((int)rawWait) - int.MinValue;
            }

            return new BNetLogonResult(false, resultKind, authError, wait, 0, string.Empty, 0);
        }

        var moduleCount = (int)r.ReadBits(3);
        for (var i = 0; i < moduleCount; i++)
        {
            _ = r.ReadBytes(4);
            _ = r.ReadBytes(4);
            _ = r.ReadBytes(32);
            _ = r.ReadBytes((int)r.ReadBits(10));
        }

        var rawPing = (uint)r.ReadBits(32);
        var pingTimeout = unchecked((int)rawPing) - int.MinValue;
        var hasRegulator = r.ReadBits(1) != 0;
        if (hasRegulator && r.ReadBits(1) != 0)
        {
            _ = r.ReadBits(32);
            _ = r.ReadBits(32);
        }

        _ = r.ReadString(8);
        _ = r.ReadString(8);
        var accountId = (uint)r.ReadBits(32);
        _ = r.ReadBits(8);
        _ = r.ReadBits(64);
        _ = r.ReadBits(8);
        var gameAccountName = r.ReadString(5, 1);
        _ = r.ReadBits(64);
        _ = r.ReadBits(32);
        _ = r.ReadBits(1);

        return new BNetLogonResult(true, 0, 0, 0, pingTimeout, gameAccountName, accountId);
    }

    private static RealmListResult ParseRealmList(byte[] data)
    {
        var r = new BitReader(data);
        var header = ReadHeader(r);
        if (header is not { Opcode: 0, Channel: 2 })
        {
            throw new InvalidDataException(
                $"Expected WOWREALM/LIST_SUBSCRIBE_RESPONSE, got opcode={header.Opcode}, channel={header.Channel}.");
        }

        if (r.ReadBits(1) != 0)
        {
            throw new InvalidDataException(
                $"Realm list request failed with response code {(int)r.ReadBits(8)}.");
        }

        var characterCountEntries = (int)r.ReadBits(7);
        var characterCounts = new List<CharacterCountInfo>(characterCountEntries);
        for (var i = 0; i < characterCountEntries; i++)
        {
            characterCounts.Add(new CharacterCountInfo(
                (byte)r.ReadBits(8),
                SkipAndReadBattlegroup(r),
                (uint)r.ReadBits(32),
                (int)r.ReadBits(16)));
        }

        var result = new RealmListResult();
        result.CharacterCounts.AddRange(characterCounts);
        r.AlignToByte();

        while (r.RemainingBits >= 11)
        {
            var nested = ReadHeader(r);
            if (nested.Channel != 2)
            {
                throw new InvalidDataException($"Unexpected nested realm-list channel {nested.Channel}.");
            }

            if (nested.Opcode == 3)
            {
                break;
            }

            if (nested.Opcode != 2)
            {
                throw new InvalidDataException($"Unexpected nested realm-list opcode {nested.Opcode}.");
            }

            var update = r.ReadBits(1) != 0;
            var realm = new RealmInfo();
            if (update)
            {
                realm.Timezone = (uint)r.ReadBits(32);
                realm.Population = BitConverter.Int32BitsToSingle(unchecked((int)(uint)r.ReadBits(32)));
                realm.Locked = r.ReadBits(8) != 0;
                _ = r.ReadBits(19);
                realm.Type = unchecked((int)((uint)r.ReadBits(32) + 0x80000000u));
                realm.Name = r.ReadString(10);
                if (r.ReadBits(1) != 0)
                {
                    realm.Version = r.ReadString(5);
                    realm.Build = (uint)r.ReadBits(32);
                    var ipBytes = r.ReadBytes(4);
                    var portBytes = r.ReadBytes(2);
                    Array.Reverse(ipBytes);
                    realm.AdvertisedAddress =
                        $"{new System.Net.IPAddress(ipBytes)}:{BinaryPrimitives.ReadUInt16BigEndian(portBytes)}";
                }

                realm.Flags = (byte)r.ReadBits(8);
            }

            realm.Region = (byte)r.ReadBits(8);
            realm.Battlegroup = SkipAndReadBattlegroup(r);
            realm.Index = (uint)r.ReadBits(32);

            var exact = characterCounts.FirstOrDefault(x =>
                x.Region == realm.Region
                && x.Battlegroup == realm.Battlegroup
                && x.Index == realm.Index);
            if (exact is not null)
            {
                realm.CharacterCount = exact.Count;
                exact.Matched = true;
            }

            if (update)
            {
                result.Realms.Add(realm);
            }

            r.AlignToByte();
        }

        return result;

        static byte SkipAndReadBattlegroup(BitReader r)
        {
            _ = r.ReadBits(12);
            return (byte)r.ReadBits(8);
        }
    }

    private static byte[] BuildRealmJoinRequest(RealmInfo realm, uint clientSeed)
    {
        var w = new BitWriter();
        WriteHeader(w, opcode: 8, channel: 2);
        w.WriteBits(clientSeed, 32);
        w.WriteBits(0, 20);
        w.WriteBits(realm.Region, 8);
        w.WriteBits(0, 12);
        w.WriteBits(realm.Battlegroup, 8);
        w.WriteBits(realm.Index, 32);
        return w.ToArray();
    }

    private static RealmJoinResult ParseRealmJoinResponse(byte[] data)
    {
        var r = new BitReader(data);
        var header = ReadHeader(r);
        if (header is not { Opcode: 8, Channel: 2 })
        {
            throw new InvalidDataException(
                $"Expected WOWREALM/JOIN_RESPONSE_V2, got opcode={header.Opcode}, channel={header.Channel}.");
        }

        if (r.ReadBits(1) != 0)
        {
            return new RealmJoinResult(false, (byte)r.ReadBits(8), 0);
        }

        var result = new RealmJoinResult(true, 0, (uint)r.ReadBits(32));
        var ipv4Count = (int)r.ReadBits(5);
        for (var i = 0; i < ipv4Count; i++)
        {
            var ip = r.ReadBytes(4);
            var port = BinaryPrimitives.ReadUInt16BigEndian(r.ReadBytes(2));
            result.IPv4Endpoints.Add($"{new System.Net.IPAddress(ip)}:{port}");
        }

        var ipv6Count = (int)r.ReadBits(5);
        for (var i = 0; i < ipv6Count; i++)
        {
            var ip = r.ReadBytes(16);
            var port = BinaryPrimitives.ReadUInt16BigEndian(r.ReadBytes(2));
            result.IPv6Endpoints.Add($"[{new System.Net.IPAddress(ip)}]:{port}");
        }

        return result;
    }

    private static RealmInfo? SelectRealm(
        IReadOnlyList<RealmInfo> realms,
        string? selectedRealm)
    {
        if (realms.Count == 0)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(selectedRealm))
        {
            return realms[0];
        }

        var selected = NormalizeRealmName(selectedRealm);
        var selectedBase = NormalizeRealmName(RemoveRealmTag(selectedRealm));

        return realms.FirstOrDefault(realm =>
                   NormalizeRealmName(realm.Name).Equals(
                       selected,
                       StringComparison.OrdinalIgnoreCase))
               ?? realms.FirstOrDefault(realm =>
                   NormalizeRealmName(RemoveRealmTag(realm.Name)).Equals(
                       selectedBase,
                       StringComparison.OrdinalIgnoreCase))
               ?? realms.FirstOrDefault(realm =>
                   NormalizeRealmName(realm.Name).Contains(
                       selectedBase,
                       StringComparison.OrdinalIgnoreCase)
                   || selectedBase.Contains(
                       NormalizeRealmName(RemoveRealmTag(realm.Name)),
                       StringComparison.OrdinalIgnoreCase));
    }

    private static string RemoveRealmTag(string value)
    {
        var bracket = value.IndexOf('[', StringComparison.Ordinal);
        return bracket >= 0 ? value[..bracket] : value;
    }

    private static string NormalizeRealmName(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToUpperInvariant(ch));
            }
        }

        return builder.ToString();
    }

    private static string DescribeModules(IEnumerable<AuthModule> modules) =>
        string.Join(
            ", ",
            modules.Select(module =>
                $"{module.Type}/{module.Region}:{module.Data.Length}b"
                + (module.Data.Length > 0 ? $":state={module.Data[0]}" : string.Empty)));

    public void Dispose() => _gate.Dispose();

    private readonly record struct PacketHeader(int Opcode, int Channel);
    private readonly record struct Component(string Program, string Platform, int Build);
    private sealed record AuthModule(string Type, string Region, byte[] ModuleId, byte[] Data);
    private sealed record BNetLogonResult(
        bool Success,
        int ResultKind,
        int AuthError,
        int Wait,
        int PingTimeout,
        string GameAccountName,
        uint AccountId);
    private sealed record BNetProof(byte[] PasswordProof, byte[] SessionKey);

    private sealed class ProofStageResult
    {
        public bool PasswordAccepted { get; set; }
        public bool HasRiskFingerprint { get; set; }
        public List<string> GameAccounts { get; } = [];
        public List<AuthModule> Modules { get; } = [];
    }

    private sealed class RealmListResult
    {
        public List<RealmInfo> Realms { get; } = [];
        public List<CharacterCountInfo> CharacterCounts { get; } = [];
    }

    private sealed record CharacterCountInfo(
        byte Region,
        byte Battlegroup,
        uint Index,
        int Count)
    {
        public bool Matched { get; set; }
    }

    private sealed class RealmInfo
    {
        public byte Region { get; set; }
        public byte Battlegroup { get; set; }
        public uint Index { get; set; }
        public int CharacterCount { get; set; }
        public uint Timezone { get; set; }
        public float Population { get; set; }
        public bool Locked { get; set; }
        public int Type { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public uint Build { get; set; }
        public string AdvertisedAddress { get; set; } = string.Empty;
        public byte Flags { get; set; }
    }

    private sealed record RealmJoinResult(bool Success, byte ResponseCode, uint ServerSeed)
    {
        public List<string> IPv4Endpoints { get; } = [];
        public List<string> IPv6Endpoints { get; } = [];
    }

    private sealed class BitReader(byte[] data)
    {
        private int _bitPosition;

        public int RemainingBits => (data.Length * 8) - _bitPosition;

        public ulong ReadBits(int bitCount)
        {
            Ensure(bitCount);
            ulong value = 0;

            while (bitCount != 0)
            {
                var bitPos = _bitPosition & 7;
                var bitsInChunk = Math.Min(8 - bitPos, bitCount);
                bitCount -= bitsInChunk;

                var mask = (1UL << bitsInChunk) - 1UL;
                var chunk = (ulong)(data[_bitPosition >> 3] >> bitPos) & mask;
                value |= chunk << bitCount;
                _bitPosition += bitsInChunk;
            }

            return value;
        }

        public string ReadString(int lengthBits, int lengthBias = 0)
        {
            var encodedLength = checked((int)ReadBits(lengthBits));
            var length = encodedLength + lengthBias;
            if (length < 0)
            {
                throw new InvalidDataException(
                    $"Negative decoded string length: encoded={encodedLength}, bias={lengthBias}.");
            }

            return Encoding.UTF8.GetString(ReadBytes(length));
        }

        public byte[] ReadBytes(int count)
        {
            AlignToByte();
            Ensure(count * 8);
            var result = data.AsSpan(_bitPosition >> 3, count).ToArray();
            _bitPosition += count * 8;
            return result;
        }

        public void AlignToByte()
        {
            var remainder = _bitPosition & 7;
            if (remainder != 0)
            {
                _bitPosition += 8 - remainder;
            }
        }

        private void Ensure(int bits)
        {
            if (_bitPosition + bits > data.Length * 8)
            {
                throw new EndOfStreamException(
                    $"Need {bits} bits at bit {_bitPosition}, packet has {data.Length * 8} bits.");
            }
        }
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _bitPosition;

        public void WriteBits(ulong value, int bitCount)
        {
            while (bitCount != 0)
            {
                var byteIndex = _bitPosition >> 3;
                var bitPos = _bitPosition & 7;
                var bitsInChunk = Math.Min(8 - bitPos, bitCount);
                bitCount -= bitsInChunk;

                while (_bytes.Count <= byteIndex)
                {
                    _bytes.Add(0);
                }

                var mask = (1UL << bitsInChunk) - 1UL;
                var chunk = (byte)(((value >> bitCount) & mask) << bitPos);
                var clearMask = (byte)~(byte)(mask << bitPos);
                _bytes[byteIndex] = (byte)((_bytes[byteIndex] & clearMask) | chunk);
                _bitPosition += bitsInChunk;
            }
        }

        public void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            Align();
            foreach (var b in bytes)
            {
                _bytes.Add(b);
            }

            _bitPosition = _bytes.Count * 8;
        }

        public void WriteFourCC(string value)
        {
            var length = Math.Min(4, value.Length);
            Span<byte> padded = stackalloc byte[4];
            Encoding.ASCII.GetBytes(value.AsSpan(0, length), padded);
            var encoded = BinaryPrimitives.ReadUInt32BigEndian(padded);
            encoded >>= (4 - length) * 8;
            WriteBits(encoded, 32);
        }

        public void WriteString(string value, int lengthBits, int lengthBias = 0)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            var encodedLength = bytes.Length - lengthBias;
            if (encodedLength < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            WriteBits((ulong)encodedLength, lengthBits);
            WriteBytes(bytes);
        }

        public byte[] ToArray() => _bytes.ToArray();

        private void Align()
        {
            var remainder = _bitPosition & 7;
            if (remainder != 0)
            {
                _bitPosition += 8 - remainder;
            }

            while (_bytes.Count < (_bitPosition + 7) / 8)
            {
                _bytes.Add(0);
            }
        }
    }

    private static class BNetSrpClient
    {
        private static readonly byte[] NBytes =
        [
            0xAB,0x24,0x43,0x63,0xA9,0xC2,0xA6,0xC3,0x3B,0x37,0xE4,0x61,0x84,0x25,0x9F,0x8B,
            0x3F,0xCB,0x8A,0x85,0x27,0xFC,0x3D,0x87,0xBE,0xA0,0x54,0xD2,0x38,0x5D,0x12,0xB7,
            0x61,0x44,0x2E,0x83,0xFA,0xC2,0x21,0xD9,0x10,0x9F,0xC1,0x9F,0xEA,0x50,0xE3,
            0x09,0xA6,0xE5,0x5E,0x23,0xA7,0x77,0xEB,0x00,0xC7,0xBA,0xBF,0xF8,0x55,0x8A,
            0x0E,0x80,0x2B,0x14,0x1A,0xA2,0xD4,0x43,0xA9,0xD4,0xAF,0xAD,0xB5,0xE1,0xF5,
            0xAC,0xA6,0x13,0x1C,0x69,0x78,0x64,0x0B,0x7B,0xAF,0x9C,0xC5,0x50,0x31,0x8A,
            0x23,0x08,0x01,0xA1,0xF5,0xFE,0x31,0x32,0x7F,0xE2,0x05,0x82,0xD6,0x0B,0xED,
            0x4D,0x55,0x32,0x41,0x94,0x29,0x6F,0x55,0x7D,0xE3,0x0F,0x77,0x19,0xE5,0x6C,
            0x30,0xEB,0xDE,0xF6,0xA7,0x86
        ];

        public static BNetProof CreatePasswordProof(string email, string password, byte[] challenge)
        {
            email = email.ToUpperInvariant();
            password = password.ToUpperInvariant();

            if (challenge.Length < 321 || challenge[0] != 0)
            {
                throw new InvalidDataException("Unexpected Password module challenge.");
            }

            var identityHash = challenge.AsSpan(1, 32).ToArray();
            var saltBytes = challenge.AsSpan(33, 32).ToArray();
            var bPublicBytes = challenge.AsSpan(65, 128).ToArray();

            var n = FromLE(NBytes);
            var g = new BigInteger(2);
            var salt = FromLE(saltBytes);
            var bPublic = FromLE(bPublicBytes);
            var k = FromLE(Sha256(Concat(ToFixedLE(n, 128), ToMinimalLE(g))));

            var emailDigest = Sha256(Encoding.UTF8.GetBytes(email));
            var pDigest = Sha256(Encoding.UTF8.GetBytes(Convert.ToHexString(emailDigest) + ":" + password));
            var p = FromLE(pDigest);
            var x = FromLE(Sha256(Concat(ToFixedLE(salt, 32), ToMinimalLE(p))));

            var a = RandomNonZero(128) % n;
            var aPublic = BigInteger.ModPow(g, a, n);
            var u = FromLE(Sha256(Concat(ToFixedLE(aPublic, 128), ToFixedLE(bPublic, 128))));

            var gx = BigInteger.ModPow(g, x, n);
            var shared = BigInteger.ModPow(Mod(bPublic - (k * gx), n), a + (u * x), n);
            var sessionKey = DeriveInterleavedSessionKey(ToFixedLE(shared, 128));
            var kSession = FromLE(sessionKey);

            var nHash = Sha256(ToFixedLE(n, 128));
            var gHash = Sha256(ToMinimalLE(g));
            var xor = new byte[32];
            for (var i = 0; i < xor.Length; i++)
            {
                xor[i] = (byte)(nHash[i] ^ gHash[i]);
            }

            var shaI = Sha256(Encoding.ASCII.GetBytes(Convert.ToHexString(identityHash)));
            var m1 = Sha256(Concat(
                xor,
                shaI,
                ToFixedLE(salt, 32),
                ToFixedLE(aPublic, 128),
                ToFixedLE(bPublic, 128),
                ToFixedLE(kSession, 64)));

            var result = new byte[1 + 128 + 32 + 128];
            result[0] = 2;
            ToFixedLE(aPublic, 128).CopyTo(result, 1);
            m1.CopyTo(result, 1 + 128);
            RandomNumberGenerator.GetBytes(128).CopyTo(result, 1 + 128 + 32);
            return new BNetProof(result, sessionKey);
        }

        private static byte[] DeriveInterleavedSessionKey(byte[] shared)
        {
            var even = new byte[64];
            var odd = new byte[64];
            for (var i = 0; i < 64; i++)
            {
                even[i] = shared[i * 2];
                odd[i] = shared[(i * 2) + 1];
            }

            var h1 = Sha256(even);
            var h2 = Sha256(odd);
            var output = new byte[64];
            for (var i = 0; i < 32; i++)
            {
                output[i * 2] = h1[i];
                output[(i * 2) + 1] = h2[i];
            }

            return output;
        }

        private static BigInteger RandomNonZero(int bytes)
        {
            while (true)
            {
                var value = RandomNumberGenerator.GetBytes(bytes);
                var n = FromLE(value);
                if (n > 0)
                {
                    return n;
                }
            }
        }

        private static BigInteger Mod(BigInteger value, BigInteger modulus)
        {
            var result = value % modulus;
            return result.Sign < 0 ? result + modulus : result;
        }

        private static BigInteger FromLE(byte[] bytes) =>
            new(bytes, isUnsigned: true, isBigEndian: false);

        private static byte[] ToMinimalLE(BigInteger value) =>
            value.ToByteArray(isUnsigned: true, isBigEndian: false);

        private static byte[] ToFixedLE(BigInteger value, int size)
        {
            var raw = ToMinimalLE(value);
            if (raw.Length > size)
            {
                return raw.AsSpan(0, size).ToArray();
            }

            var result = new byte[size];
            raw.CopyTo(result, 0);
            return result;
        }

        private static byte[] Sha256(byte[] data) => SHA256.HashData(data);

        private static byte[] Concat(params byte[][] arrays)
        {
            var length = arrays.Sum(x => x.Length);
            var result = new byte[length];
            var offset = 0;
            foreach (var array in arrays)
            {
                Buffer.BlockCopy(array, 0, result, offset, array.Length);
                offset += array.Length;
            }

            return result;
        }
    }

    private static class BNetCrypto
    {
        private static readonly byte[] ServerEncryptionSeed =
        [
            0x68, 0xE0, 0xC7, 0x2E, 0xDD, 0xD6, 0xD2, 0xF3,
            0x1E, 0x5A, 0xB1, 0x55, 0xB1, 0x8B, 0x63, 0x1E
        ];

        private static readonly byte[] ClientDecryptionSeed =
        [
            0xDE, 0xA9, 0x65, 0xAE, 0x54, 0x3A, 0x1E, 0x93,
            0x9E, 0x69, 0x0C, 0xAA, 0x68, 0xDE, 0x78, 0x39
        ];

        public static byte[] DeriveClientToServerKey(byte[] sessionKey)
        {
            using var hmac = new HMACSHA256(sessionKey);
            return hmac.ComputeHash(ClientDecryptionSeed);
        }

        public static byte[] DeriveServerToClientKey(byte[] sessionKey)
        {
            using var hmac = new HMACSHA256(sessionKey);
            return hmac.ComputeHash(ServerEncryptionSeed);
        }
    }

    private sealed class Rc4Stream(ReadOnlySpan<byte> key)
    {
        private readonly byte[] _s = CreateState(key);
        private int _i;
        private int _j;

        public void ProcessInPlace(Span<byte> data)
        {
            for (var n = 0; n < data.Length; n++)
            {
                _i = (_i + 1) & 0xFF;
                _j = (_j + _s[_i]) & 0xFF;
                (_s[_i], _s[_j]) = (_s[_j], _s[_i]);

                var keyByte = _s[(_s[_i] + _s[_j]) & 0xFF];
                data[n] ^= keyByte;
            }
        }

        private static byte[] CreateState(ReadOnlySpan<byte> key)
        {
            if (key.IsEmpty)
            {
                throw new ArgumentException("RC4 key must not be empty.", nameof(key));
            }

            var s = new byte[256];
            for (var n = 0; n < 256; n++)
            {
                s[n] = (byte)n;
            }

            var j = 0;
            for (var n = 0; n < 256; n++)
            {
                j = (j + s[n] + key[n % key.Length]) & 0xFF;
                (s[n], s[j]) = (s[j], s[n]);
            }

            return s;
        }
    }
}
