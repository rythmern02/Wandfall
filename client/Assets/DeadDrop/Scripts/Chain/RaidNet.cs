using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using NativeWebSocket;
using Newtonsoft.Json.Linq;
using Solana.Unity.Rpc;
using Solana.Unity.Rpc.Models;
using Solana.Unity.Rpc.Types;
using Solana.Unity.SDK;
using Solana.Unity.Wallet;
using UnityEngine;

namespace DeadDrop.Chain
{
    public sealed class RaidNet : IDisposable
    {
        const string DelegationProgram = "DELeGGvXpWV2fqJUhqcF5ZSYMS4JTLjteaAMARRSaeSh";
        readonly IRpcClient baseRpc = ClientFactory.GetClient(Ids.BaseRpc);
        readonly CancellationTokenSource lifetime = new();
        readonly ConcurrentQueue<byte[]> messages = new();
        readonly Dictionary<int, PublicKey> requests = new();
        readonly Dictionary<int, PublicKey> subscriptions = new();
        readonly Dictionary<string, ulong> slots = new();
        readonly List<PublicKey> playerAccounts = new();
        IRpcClient tee;
        IWebSocket socket;
        Account session;
        PublicKey raid, owner, localBag, raidLog;
        int nextRequest;
        string blockhash;
        double nextBlockhash, feedStarted, lastRaidUpdate;
        uint latestTick;
        bool live, finished, refreshing, connecting;
        double nextBagSubscription;
        int sendsInFlight;
        public bool Connected => live && blockhash != null && socket?.State == WebSocketState.Open &&
            Time.realtimeSinceStartupAsDouble - lastRaidUpdate <= 3;
        /// Rollup state is arriving (spectators have no blockhash, so they use this instead of Connected).
        public bool Receiving => live && socket?.State == WebSocketState.Open &&
            Time.realtimeSinceStartupAsDouble - lastRaidUpdate <= 3;
        public uint Tick => latestTick;
        public PublicKey LocalPlayer { get; private set; }
        /// The raid account (for the public raid-record link).
        public PublicKey RaidAddress => raid;
        public event Action<byte[]> RaidChanged;
        public event Action<string, byte[]> PlayerChanged;
        public event Action<byte[]> BagChanged;
        public event Action<byte[]> LogChanged;
        public event Action<string> Status;
        /// Lobby seats while waiting on Solana: (joined, seats, private lobby).
        public event Action<int, int, bool> LobbyChanged;
        public event Action<string> LobbyClosed;
        /// Watching without a seat: no wallet, no bag, no inputs (spectators and the big screen).
        public bool Spectating { get; private set; }
        public ulong RaidId { get; private set; }

        static bool OpenLobby(byte[] lobby) => ValidRaid(lobby) &&
            lobby[Layout.RaidState] == (byte)RaidState.Lobby && lobby[Layout.RaidPlayerCount] < lobby[Layout.RaidRules + 1];

        static bool ValidRaid(byte[] state) => state != null && state.Length > Layout.RaidPlayerCount;

        static bool CanWatch(byte[] state) => ValidRaid(state) && state[Layout.RaidState] <= (byte)RaidState.Live;

        async UniTask<ulong> RaidsCreated()
        {
            var config = await ReadBase(Pdas.Config());
            if (config == null || config.Length < Layout.ConfigRaidsCreated + 8)
                throw new InvalidOperationException("Devnet config is unavailable.");
            return Layout.U64(config, Layout.ConfigRaidsCreated);
        }

        /// Join the newest open Free Play lobby, or the private / Free Play lobby with this code (raid number).
        public async UniTask Join(ulong? code = null)
        {
            var ct = lifetime.Token;
            ulong created = await RaidsCreated();
            byte[] lobby = null;
            ulong id = 0;
            if (code is ulong wanted)
            {
                if (wanted >= created) throw new InvalidOperationException($"No raid #{wanted} yet.");
                id = wanted;
                raid = Pdas.Raid(id);
                lobby = await ReadBase(raid);
                ct.ThrowIfCancellationRequested();
                if (!OpenLobby(lobby)) throw new InvalidOperationException($"Raid #{id} has started or is full. Try WATCH RAID.");
            }
            else
            {
                for (ulong i = 0; i < Math.Min(created, 8); i++)
                {
                    id = created - 1 - i;
                    raid = Pdas.Raid(id);
                    lobby = await ReadBase(raid);
                    ct.ThrowIfCancellationRequested();
                    if (OpenLobby(lobby) && lobby[Layout.RaidMode] == 0) break;
                    lobby = null;
                }
                if (lobby == null) throw new InvalidOperationException("No open Free Play raid. Start the devnet keeper (keeper/host.ts).");
            }
            RaidId = id;

            Status?.Invoke($"Raid #{id}  ·  Connect devnet wallet");
            var account = Web3.Account ?? await Web3.Instance.LoginWalletAdapter();
            ct.ThrowIfCancellationRequested();
            if (account == null) throw new InvalidOperationException("Wallet connection cancelled.");
            owner = account.PublicKey;
            LocalPlayer = Pdas.Player(raid, owner);
            localBag = Pdas.Bag(raid, owner);
            raidLog = Pdas.RaidLog(raid);
            Debug.Log($"[DeadDrop] Devnet wallet {owner.Key}");
            var balance = await baseRpc.GetBalanceAsync(owner, Commitment.Confirmed);
            ct.ThrowIfCancellationRequested();
            if (!balance.WasSuccessful || balance.Result.Value < 30_000_000)
                throw new InvalidOperationException($"Devnet SOL needed for join. Wallet {owner.Key[..8]}…");

            session = new Account();
            var hash = await baseRpc.GetLatestBlockHashAsync(Commitment.Confirmed);
            ct.ThrowIfCancellationRequested();
            if (!hash.WasSuccessful || string.IsNullOrEmpty(hash.Result?.Value?.Blockhash))
                throw new InvalidOperationException("Could not obtain a devnet blockhash.");
            var tx = NewTransaction(owner, hash.Result.Value.Blockhash,
                Ix.CreateSessionV2(owner, session.PublicKey, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 360, 3_000_000),
                Ix.JoinRaid(raid, owner, session.PublicKey));
            var message = tx.CompileMessage();
            tx.Signatures = new List<SignaturePubKeyPair>
            {
                new() { PublicKey = owner, Signature = new byte[64] },
                new() { PublicKey = session.PublicKey, Signature = session.Sign(message) },
            };
            Status?.Invoke($"Raid #{id}  ·  Approve join and session");
            var signed = await Web3.Wallet.SignTransaction(tx);
            ct.ThrowIfCancellationRequested();
            if (signed == null) throw new InvalidOperationException("Raid approval cancelled.");
            var sent = await baseRpc.SendTransactionAsync(signed.Serialize(), true, Commitment.Confirmed);
            ct.ThrowIfCancellationRequested();
            if (!sent.WasSuccessful)
                throw new InvalidOperationException("Devnet rejected the join transaction.");
            bool confirmed = false;
            for (int i = 0; i < 30; i++)
            {
                ct.ThrowIfCancellationRequested();
                var result = await baseRpc.GetSignatureStatusesAsync(new List<string> { sent.Result }, true);
                var status = result.Result?.Value?.FirstOrDefault();
                if (status?.Error != null) throw new InvalidOperationException("The join transaction failed on devnet.");
                if (status?.ConfirmationStatus is "confirmed" or "finalized") { confirmed = true; break; }
                await UniTask.Delay(250, cancellationToken: ct);
            }
            if (!confirmed) throw new InvalidOperationException("Join confirmation timed out.");
            ct.ThrowIfCancellationRequested();

            Status?.Invoke($"Raid #{id}  ·  Waiting for the keeper");
            WatchLobby().Forget();
            Reconnect().Forget();
        }

        /// Spectate a raid without joining: the raid with this code, else the newest raid that is live
        /// (or about to start). Reads only public accounts; bags stay private (no hidden-info leak).
        public async UniTask Watch(ulong? code = null)
        {
            var ct = lifetime.Token;
            ulong created = await RaidsCreated();
            ulong id = code ?? ulong.MaxValue;
            if (code is ulong wanted && wanted >= created) throw new InvalidOperationException($"No raid #{wanted} yet.");
            if (code != null)
            {
                var (state, delegated) = await ReadRaidBase(Pdas.Raid(id));
                ct.ThrowIfCancellationRequested();
                if (!delegated && !CanWatch(state))
                    throw new InvalidOperationException($"Raid #{id} is unavailable or has ended. Clear the code to watch the latest raid.");
            }
            else
            {
                ulong lobbyId = ulong.MaxValue;
                for (ulong i = 0; i < Math.Min(created, 8) && id == ulong.MaxValue; i++)
                {
                    ulong candidate = created - 1 - i;
                    var (state, delegated) = await ReadRaidBase(Pdas.Raid(candidate));
                    ct.ThrowIfCancellationRequested();
                    if (delegated || CanWatch(state) && state[Layout.RaidState] == (byte)RaidState.Live)
                        id = candidate;
                    else if (lobbyId == ulong.MaxValue && CanWatch(state)) lobbyId = candidate;
                }
                if (id == ulong.MaxValue) id = lobbyId;
                if (id == ulong.MaxValue) throw new InvalidOperationException("No raid to watch right now.");
            }
            RaidId = id;
            raid = Pdas.Raid(id);
            raidLog = Pdas.RaidLog(raid);
            Spectating = true;
            session = new Account(); // throwaway key for the rollup auth token; it can't read any bag
            Status?.Invoke($"Watching raid #{id}");
            WatchLobby().Forget();
            Reconnect().Forget();
        }

        /// Seat count from Solana until the raid is delegated to the rollup.
        async UniTaskVoid WatchLobby()
        {
            var ct = lifetime.Token;
            try
            {
                while (!live && !finished && !ct.IsCancellationRequested)
                {
                    try
                    {
                        var (lobby, delegated) = await ReadRaidBase(raid);
                        if (ct.IsCancellationRequested || live || finished) return;
                        if (ValidRaid(lobby) && lobby[Layout.RaidState] >= (byte)RaidState.Ended)
                        {
                            CloseLobby((RaidState)lobby[Layout.RaidState]);
                            return;
                        }
                        if (ValidRaid(lobby) && lobby[Layout.RaidState] == (byte)RaidState.Lobby)
                            LobbyChanged?.Invoke(lobby[Layout.RaidPlayerCount], lobby[Layout.RaidRules + 1], lobby[Layout.RaidMode] != 0);
                        else if (delegated || ValidRaid(lobby)) LobbyChanged?.Invoke(-1, 0, false);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception) { /* Retry a failed lobby poll. The rollup feed drives the raid. */ }
                    await UniTask.Delay(1500, cancellationToken: ct);
                }
            }
            catch (OperationCanceledException) { }
        }

        async UniTask<(byte[] State, bool Delegated)> ReadRaidBase(PublicKey key)
        {
            var result = await baseRpc.GetAccountInfoAsync(key, Commitment.Confirmed);
            if (!result.WasSuccessful) throw new InvalidOperationException("Unable to check the devnet raid. Try again.");
            var account = result.Result?.Value;
            return (account?.Owner == Ids.Game.Key && account.Data?.Count > 0
                ? Convert.FromBase64String(account.Data[0]) : null, account?.Owner == DelegationProgram);
        }

        void CloseLobby(RaidState phase)
        {
            finished = true;
            CloseSocket().Forget();
            LobbyClosed?.Invoke(phase == RaidState.Cancelled
                ? $"Raid #{RaidId} was cancelled. Choose another raid."
                : $"Raid #{RaidId} has ended. Choose another raid.");
        }

        async UniTask<byte[]> ReadBase(PublicKey key)
        {
            var result = await baseRpc.GetAccountInfoAsync(key, Commitment.Confirmed);
            var account = result.Result?.Value;
            return account?.Owner == Ids.Game.Key && account.Data?.Count > 0
                ? Convert.FromBase64String(account.Data[0]) : null;
        }

        async UniTaskVoid Reconnect()
        {
            if (connecting || lifetime.IsCancellationRequested) return;
            connecting = true;
            var ct = lifetime.Token;
            try
            {
                if (live) Status?.Invoke("Reconnecting to MagicBlock…");
                await CloseSocket();
                var token = Uri.EscapeDataString(await TeeAuth.GetToken(Ids.TeeRpc, session));
                ct.ThrowIfCancellationRequested();
                tee = ClientFactory.GetClient($"{Ids.TeeRpc}/?token={token}");
                string wsUrl = $"{Ids.TeeRpc.Replace("https://", "wss://")}/?token={token}";
                var connection = WebSocket.Create(wsUrl, null);
                socket = connection;
                feedStarted = Time.realtimeSinceStartupAsDouble;
                connection.OnMessage += bytes => { if (ReferenceEquals(socket, connection)) messages.Enqueue(bytes); };
                connection.OnOpen += () => { if (ReferenceEquals(socket, connection)) messages.Enqueue(Array.Empty<byte>()); };
                ConnectSocket(connection).Forget();
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                // Auth/open can fail during connectivity changes. Keep credentials out of logs.
                feedStarted = Time.realtimeSinceStartupAsDouble;
                Status?.Invoke("MagicBlock unavailable  ·  Retrying");
            }
            finally { connecting = false; }
        }

        static async UniTaskVoid ConnectSocket(IWebSocket connection)
        {
            try { await connection.Connect(); }
            catch (Exception) { /* Tick retries failed connections. */ }
        }

        async UniTask CloseSocket()
        {
            var old = socket;
            socket = null;
            requests.Clear();
            subscriptions.Clear();
            while (messages.TryDequeue(out _)) { }
            if (old?.State is WebSocketState.Open or WebSocketState.Connecting)
            {
                try { await old.Close(); }
                catch (Exception) { /* The connection can close while this request is queued. */ }
            }
        }

        public void Pump()
        {
            if (finished || session == null || feedStarted == 0 && socket == null) return;
            while (messages.TryDequeue(out var message))
            {
                if (message.Length == 0)
                {
                    Subscribe(raid).Forget();
                    foreach (var player in playerAccounts) Subscribe(player).Forget();
                    if (live)
                    {
                        if (localBag != null) Subscribe(localBag).Forget();
                        Subscribe(raidLog).Forget();
                    }
                }
                else ReadMessage(message);
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (live && localBag != null && socket?.State == WebSocketState.Open && now >= nextBagSubscription &&
                !requests.ContainsValue(localBag) && !subscriptions.ContainsValue(localBag))
            {
                nextBagSubscription = now + 3;
                Subscribe(localBag).Forget();
            }
            if (socket?.State == WebSocketState.Open && live && !Spectating && !refreshing && now >= nextBlockhash)
                RefreshBlockhash().Forget();
            // A lobby can be quiet before delegation. Active raids receive crank updates at 20 Hz.
            if ((socket == null || socket.State != WebSocketState.Open) && now - feedStarted >= 2 ||
                live && now - Math.Max(feedStarted, lastRaidUpdate) > 3)
                Reconnect().Forget();
        }

        async UniTaskVoid Subscribe(PublicKey key)
        {
            var connection = socket;
            if (connection?.State != WebSocketState.Open) return;
            int request = ++nextRequest;
            requests.Add(request, key);
            string payload = $"{{\"jsonrpc\":\"2.0\",\"id\":{request},\"method\":\"accountSubscribe\",\"params\":[\"{key.Key}\",{{\"encoding\":\"base64\",\"commitment\":\"processed\"}}]}}";
            try { await connection.Send(Encoding.UTF8.GetBytes(payload)); }
            catch (Exception)
            {
                requests.Remove(request);
                if (ReferenceEquals(socket, connection)) Reconnect().Forget();
            }
        }

        void ReadMessage(byte[] message)
        {
            try
            {
                var json = JObject.Parse(Encoding.UTF8.GetString(message));
                if (json["id"]?.Value<int>() is int id && requests.Remove(id, out var requested))
                {
                    if (json["result"]?.Type != JTokenType.Integer)
                    {
                        if (localBag != null && requested.Equals(localBag))
                        {
                            nextBagSubscription = Time.realtimeSinceStartupAsDouble + 3;
                            return;
                        }
                        Reconnect().Forget();
                        return;
                    }
                    subscriptions[json["result"].Value<int>()] = requested;
                    Bootstrap(requested, socket).Forget();
                    return;
                }
                var args = json["params"];
                if (json["method"]?.Value<string>() != "accountNotification" ||
                    args?["subscription"]?.Value<int>() is not int sub ||
                    !subscriptions.TryGetValue(sub, out var key)) return;
                var result = args["result"];
                var value = result?["value"];
                if (value?["owner"]?.Value<string>() != Ids.Game.Key) return;
                Receive(key, result["context"]["slot"].Value<ulong>(), value["data"][0].Value<string>(), false);
            }
            catch (Exception e) when (e is Newtonsoft.Json.JsonException or FormatException or InvalidOperationException)
            {
                // An invalid frame cannot update the simulation.
            }
        }

        async UniTaskVoid Bootstrap(PublicKey key, IWebSocket connection)
        {
            try
            {
                var rpc = tee;
                var result = await rpc.GetAccountInfoAsync(key, Commitment.Processed);
                if (lifetime.IsCancellationRequested || !ReferenceEquals(socket, connection)) return;
                var account = result.Result?.Value;
                if (account?.Owner == Ids.Game.Key && account.Data?.Count > 0)
                    Receive(key, result.Result.Context.Slot, account.Data[0], true);
            }
            catch (Exception) { /* The subscription remains authoritative. */ }
        }

        void Receive(PublicKey key, ulong slot, string encoded, bool bootstrap)
        {
            if (slots.TryGetValue(key.Key, out ulong previous) && (slot < previous || bootstrap && slot == previous)) return;
            byte[] state = Convert.FromBase64String(encoded);
            if (key.Key == raid.Key)
            {
                if (state.Length < Layout.RaidDoors + 10) return;
                var phase = (RaidState)state[Layout.RaidState];
                if (phase < RaidState.Live) return;
                if (!live && phase > RaidState.Live)
                {
                    CloseLobby(phase);
                    return;
                }
                uint tick = Layout.U32(state, Layout.RaidTick);
                if (tick < latestTick) return;
                slots[key.Key] = slot;
                latestTick = tick;
                lastRaidUpdate = Time.realtimeSinceStartupAsDouble;
                live = phase == RaidState.Live;
                if (live && playerAccounts.Count == 0)
                {
                    Subscribe(raidLog).Forget();
                    int count = Math.Min((int)state[Layout.RaidPlayerCount], Layout.MaxPlayers);
                    for (int i = 0; i < count; i++)
                    {
                        var player = Pdas.Player(raid, new PublicKey(state.AsSpan(Layout.RaidPlayers + i * 32, 32).ToArray()));
                        playerAccounts.Add(player);
                        Subscribe(player).Forget();
                    }
                }
                RaidChanged?.Invoke(state);
                if (!live)
                {
                    finished = true;
                    CloseSocket().Forget();
                }
                return;
            }
            if (localBag != null && key.Equals(localBag))
            {
                if (state.Length < Layout.BagItems + Layout.BagSlots * Layout.ItemSize) return;
                slots[key.Key] = slot;
                BagChanged?.Invoke(state);
                return;
            }
            if (key.Equals(raidLog))
            {
                if (state.Length < Layout.LogKills + Layout.MaxPlayers * Layout.KillSize) return;
                slots[key.Key] = slot;
                LogChanged?.Invoke(state);
                return;
            }
            if (state.Length < Layout.PlayerExtractStart + 4) return;
            slots[key.Key] = slot;
            PlayerChanged?.Invoke(key.Key, state);
        }

        async UniTaskVoid RefreshBlockhash()
        {
            refreshing = true;
            nextBlockhash = Time.realtimeSinceStartupAsDouble + 1;
            try
            {
                var rpc = tee;
                var result = await rpc.GetLatestBlockHashAsync(Commitment.Processed);
                if (ReferenceEquals(rpc, tee) && !lifetime.IsCancellationRequested && result.WasSuccessful &&
                    !string.IsNullOrEmpty(result.Result?.Value?.Blockhash))
                {
                    blockhash = result.Result.Value.Blockhash;
                    nextBlockhash = Time.realtimeSinceStartupAsDouble + 15;
                }
            }
            catch (Exception) { /* Retry on the next blockhash refresh. */ }
            finally { refreshing = false; }
        }

        public bool TrySend(ulong counter, Vector2Int delta, bool sprint, Vector2Int aim) =>
            Connected && TrySendAction(Ix.Input(raid, owner, session.PublicKey, latestTick, counter,
                (short)delta.x, (short)delta.y, sprint, (short)aim.x, (short)aim.y));

        public bool TryCast(PublicKey target, Vector2Int aim) =>
            Connected && TrySendAction(Ix.Cast(raid, owner, session.PublicKey, target, Tick > 2 ? Tick - 2 : 0,
                (short)aim.x, (short)aim.y));

        public bool TryFocus(bool swap) =>
            Connected && TrySendInteraction(Ix.SpellFocus(raid, owner, session.PublicKey, swap));

        public bool TryStartInteraction(bool extract, byte slot) =>
            Connected && TrySendInteraction(Ix.StartInteraction(raid, owner, session.PublicKey, extract, slot));

        public bool TryFinishInteraction(bool extract, byte pouch) =>
            Connected && TrySendInteraction(extract ? Ix.Extract(raid, owner, session.PublicKey)
                : Ix.FinishOpen(raid, owner, session.PublicKey, pouch));

        public bool TryToggleDoor(byte door) => Connected && TrySendInteraction(Ix.ToggleDoor(raid, owner, session.PublicKey, door));
        public bool TryUseItem(byte slot) => Connected && TrySendInteraction(Ix.UseItem(raid, owner, session.PublicKey, slot));
        public bool TryDropItem(byte slot, byte pouch) =>
            Connected && TrySendInteraction(Ix.DropItem(raid, owner, session.PublicKey, slot, pouch));
        public bool TryPickupPouch(PublicKey source, byte index, byte pouch) =>
            Connected && TrySendInteraction(Ix.PickupPouch(raid, owner, session.PublicKey, source, index, pouch));
        public bool TryPickupBody(PublicKey victim) => Connected && TrySendInteraction(Ix.PickupBody(raid, owner, session.PublicKey, victim));

        bool TrySendInteraction(TransactionInstruction instruction)
        {
            if (sendsInFlight >= 8) return false;
            SendInteraction(instruction).Forget();
            return true;
        }

        async UniTaskVoid SendInteraction(TransactionInstruction instruction)
        {
            // Interaction payloads repeat across attempts. Use a new blockhash to avoid duplicate signatures.
            var rpc = tee;
            sendsInFlight++;
            try
            {
                var result = await rpc.GetLatestBlockHashAsync(Commitment.Processed);
                string recentHash = result.Result?.Value?.Blockhash;
                if (string.IsNullOrEmpty(recentHash) || !Connected ||
                    lifetime.IsCancellationRequested || !ReferenceEquals(tee, rpc)) return;
                var tx = NewTransaction(session.PublicKey, recentHash, instruction);
                tx.Sign(session);
                await rpc.SendTransactionAsync(tx.Serialize(), true, Commitment.Processed);
            }
            catch (Exception) { /* The interaction can be retried if its state is not confirmed. */ }
            finally { sendsInFlight--; }
        }

        bool TrySendAction(TransactionInstruction instruction)
        {
            if (sendsInFlight >= 8) return false;
            var tx = NewTransaction(session.PublicKey, blockhash, instruction);
            tx.Sign(session);
            Send(tx).Forget();
            return true;
        }

        async UniTaskVoid Send(Transaction tx)
        {
            sendsInFlight++;
            try { await tee.SendTransactionAsync(tx.Serialize(), true, Commitment.Processed); }
            catch (Exception) { /* Only subscribed state acknowledges input. */ }
            finally { sendsInFlight--; }
        }

        static Transaction NewTransaction(PublicKey payer, string hash, params TransactionInstruction[] instructions) =>
            new()
            {
                FeePayer = payer, RecentBlockHash = hash, Instructions = new List<TransactionInstruction>(instructions),
                Signatures = new List<SignaturePubKeyPair>(),
            };

        public void Dispose()
        {
            lifetime.Cancel();
            CloseSocket().Forget();
            lifetime.Dispose();
        }
    }
}
