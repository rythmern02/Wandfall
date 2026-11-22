// Spike 5 (throwaway): session keys in Unity.
// 1. Connect the wallet (Mobile Wallet Adapter on Android).
// 2. ONE wallet approval: a single transaction that creates a V2 session token AND joins the newest lobby.
// 3. A keeper (tools/keeper/spike5.ts) adds a bot, locks the raid and moves it to the Private ER.
// 4. The session key (in memory, never leaves the app) signs N input transactions on the Private ER. No popups.
// Every step logs "[Spike5] ..." so `adb logcat` shows the result.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Cysharp.Threading.Tasks;
using DeadDrop.Chain;
using Solana.Unity.Rpc;
using Solana.Unity.Rpc.Models;
using Solana.Unity.Rpc.Types;
using Solana.Unity.SDK;
using Solana.Unity.Wallet;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DeadDrop.Spikes
{
    public class Spike5 : MonoBehaviour
    {
        public int inputs = 50;
        readonly List<string> lines = new();
        int walletApprovals;
        bool running;
        GUIStyle style;

        void Log(string s) { lines.Add(s); if (lines.Count > 14) lines.RemoveAt(0); Debug.Log($"[Spike5] {s}"); }

        void OnGUI()
        {
            style ??= new GUIStyle(GUI.skin.label) { fontSize = 34, wordWrap = true };
            var bs = new GUIStyle(GUI.skin.button) { fontSize = 40 };
            GUILayout.BeginArea(new Rect(40, 30, Screen.width - 80, Screen.height - 60));
            GUILayout.Label("Dead Drop: spike 5 (session keys)", style);
            if (!running && GUILayout.Button("Start spike 5", bs, GUILayout.Height(110))) Run().Forget();
            GUILayout.Label($"Wallet approvals so far: {walletApprovals}", style);
            foreach (var l in lines) GUILayout.Label(l, style);
            GUILayout.EndArea();
        }

        async UniTaskVoid Run()
        {
            running = true;
            try
            {
                var baseRpc = ClientFactory.GetClient(Ids.BaseRpc);
                // 1. Connect (MWA authorize; cached by the wallet afterwards).
                var owner = Web3.Account ?? await Web3.Instance.LoginWalletAdapter();
                if (owner == null) { Log("wallet connect cancelled"); return; }
                Log($"wallet {owner.PublicKey}");
                // Devnet SOL for rent: the keeper funds this wallet (test SOL, devnet only).
                for (var i = 0; i < 120; i++)
                {
                    var bal = await baseRpc.GetBalanceAsync(owner.PublicKey, Commitment.Confirmed);
                    if (bal.WasSuccessful && bal.Result.Value >= 30_000_000) break;
                    if (i % 10 == 0) Log("waiting for devnet SOL (keeper funds it)...");
                    await UniTask.Delay(1000);
                }
                // 2. Newest lobby.
                var cfg = await baseRpc.GetAccountInfoAsync(Pdas.Config(), Commitment.Confirmed);
                var raidId = Layout.U64(Convert.FromBase64String(cfg.Result.Value.Data[0]), Layout.ConfigRaidsCreated) - 1;
                var raid = Pdas.Raid(raidId);
                Log($"lobby raid #{raidId} {raid}");

                // 3. THE one wallet approval: session token (valid 6 min) + join, one transaction.
                var session = new Account();
                var bh = await baseRpc.GetLatestBlockHashAsync(Commitment.Confirmed);
                var tx = new Transaction
                {
                    FeePayer = owner.PublicKey,
                    RecentBlockHash = bh.Result.Value.Blockhash,
                    Instructions = new List<TransactionInstruction>
                    {
                        Ix.CreateSessionV2(owner.PublicKey, session.PublicKey, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 360, 3_000_000),
                        Ix.JoinRaid(raid, owner.PublicKey, session.PublicKey),
                    },
                    Signatures = new List<SignaturePubKeyPair>(),
                };
                // Slot 0 = wallet (fee payer, filled by the wallet), slot 1 = session key. Solana.Unity's
                // PartialSign would serialize only the slots already signed, which the cluster rejects.
                var msg = tx.CompileMessage();
                tx.Signatures = new List<SignaturePubKeyPair>
                {
                    new() { PublicKey = owner.PublicKey, Signature = new byte[64] },
                    new() { PublicKey = session.PublicKey, Signature = session.Sign(msg) },
                };
                walletApprovals++;
                var signed = await Web3.Wallet.SignTransaction(tx);
                var sent = await baseRpc.SendTransactionAsync(signed.Serialize(), true, Commitment.Confirmed);
                if (!sent.WasSuccessful) { Log($"join failed: {sent.Reason}"); return; }
                Log($"joined with session key {session.PublicKey.Key[..8]}... (approval #{walletApprovals})");
                await WaitConfirmed(baseRpc, sent.Result);

                // 4. Private ER, authenticated with the SESSION key (no wallet).
                var token = await TeeAuth.GetToken(Ids.TeeRpc, session);
                var tee = ClientFactory.GetClient($"{Ids.TeeRpc}?token={token}");
                Log("waiting for the keeper to lock + start the raid...");
                byte[] raidData = null;
                for (var i = 0; i < 300; i++)
                {
                    var ai = await tee.GetAccountInfoAsync(raid, Commitment.Processed);
                    if (ai.WasSuccessful && ai.Result?.Value != null && ai.Result.Value.Owner == Ids.Game.Key)
                    {
                        raidData = Convert.FromBase64String(ai.Result.Value.Data[0]);
                        if (raidData[Layout.RaidState] == (byte)RaidState.Live) break;
                    }
                    await UniTask.Delay(1000);
                }
                if (raidData == null || raidData[Layout.RaidState] != (byte)RaidState.Live) { Log("raid never went live"); return; }
                Log($"raid LIVE on the Private ER, tick {Layout.U32(raidData, Layout.RaidTick)}");

                // 5. N inputs signed by the session key. No wallet involved.
                var teeBh = (await tee.GetLatestBlockHashAsync(Commitment.Processed)).Result.Value.Blockhash;
                var ok = 0;
                var ms = new List<double>();
                var player = Pdas.Player(raid, owner.PublicKey);
                for (var n = 1; n <= inputs; n++)
                {
                    var r = await tee.GetAccountInfoAsync(raid, Commitment.Processed);
                    var tick = Layout.U32(Convert.FromBase64String(r.Result.Value.Data[0]), Layout.RaidTick);
                    var itx = new Transaction
                    {
                        FeePayer = session.PublicKey,
                        RecentBlockHash = teeBh,
                        Instructions = new List<TransactionInstruction> { Ix.Input(raid, owner.PublicKey, session.PublicKey, tick, (ulong)n, 20, 0, false, 1, 0) },
                        Signatures = new List<SignaturePubKeyPair>(),
                    };
                    itx.Sign(session);
                    var sw = Stopwatch.StartNew();
                    var s = await tee.SendTransactionAsync(itx.Serialize(), true, Commitment.Processed);
                    if (s.WasSuccessful && await WaitConfirmed(tee, s.Result)) { ok++; ms.Add(sw.Elapsed.TotalMilliseconds); }
                    if (n % 10 == 0) Log($"inputs {ok}/{n} ok");
                }
                var pd = Convert.FromBase64String((await tee.GetAccountInfoAsync(player, Commitment.Processed)).Result.Value.Data[0]);
                ms.Sort();
                var p50 = ms.Count > 0 ? ms[ms.Count / 2] : 0;
                var p90 = ms.Count > 0 ? ms[(int)(ms.Count * 0.9)] : 0;
                Log($"RESULT walletApprovals={walletApprovals} sessionInputsOk={ok}/{inputs} onchainCounter={Layout.U64(pd, Layout.PlayerLastCounter)} x={Layout.I32(pd, Layout.PlayerX)} confirm p50={p50:F0}ms p90={p90:F0}ms");
            }
            catch (Exception e) { Log($"error: {e.Message}"); Debug.LogException(e); }
            finally { running = false; }
        }

        static async UniTask<bool> WaitConfirmed(IRpcClient rpc, string sig)
        {
            for (var i = 0; i < 60; i++)
            {
                var st = await rpc.GetSignatureStatusesAsync(new List<string> { sig }, true);
                var v = st.WasSuccessful ? st.Result?.Value?.FirstOrDefault() : null;
                if (v != null) return v.Error == null;
                await UniTask.Delay(50);
            }
            return false;
        }
    }
}
