// Dead Drop chain constants, PDAs, instruction builders and raw account readers.
// Offsets are verified against Anchor's decoder by tools/keeper/check_offsets.ts. Devnet only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Solana.Unity.Rpc.Models;
using Solana.Unity.Wallet;

namespace DeadDrop.Chain
{
    public static class Ids
    {
        public static readonly PublicKey Game = new("EjcVLx5o2pDQVEmjhXnZoGvgsXTJcQcsntXy8KQmHCPi");
        public static readonly PublicKey Vault = new("GHoNCjGn2vz6DxcB4UAFJi1NgoV8ovPZDvf26gtwvpiC");
        public static readonly PublicKey SessionProgram = new("KeyspM2ssCJbqUhQ4k7sveSiY4WjnYsrXkC8oDbwde5");
        public static readonly PublicKey System = new("11111111111111111111111111111111");
        public static readonly PublicKey Magic = new("Magic11111111111111111111111111111111111111");
        public static readonly PublicKey MagicContext = new("MagicContext1111111111111111111111111111111");
        public const string BaseRpc = "https://api.devnet.solana.com";
        public const string TeeRpc = "https://devnet-tee.magicblock.app";
    }

    public static class Pdas
    {
        static PublicKey Find(PublicKey program, params byte[][] seeds)
        {
            PublicKey.TryFindProgramAddress(seeds, program, out var pda, out _);
            return pda;
        }
        static byte[] U64(ulong v) => BitConverter.GetBytes(v); // little-endian on all our targets
        public static PublicKey Config() => Find(Ids.Game, Encoding.UTF8.GetBytes("config"));
        public static PublicKey Raid(ulong id) => Find(Ids.Game, Encoding.UTF8.GetBytes("raid"), U64(id));
        public static PublicKey RaidLog(PublicKey raid) => Find(Ids.Game, Encoding.UTF8.GetBytes("raid_log"), raid.KeyBytes);
        public static PublicKey RaidSecret(PublicKey raid) => Find(Ids.Game, Encoding.UTF8.GetBytes("raid_secret"), raid.KeyBytes);
        public static PublicKey Player(PublicKey raid, PublicKey owner) => Find(Ids.Game, Encoding.UTF8.GetBytes("player"), raid.KeyBytes, owner.KeyBytes);
        public static PublicKey Bag(PublicKey raid, PublicKey owner) => Find(Ids.Game, Encoding.UTF8.GetBytes("bag"), raid.KeyBytes, owner.KeyBytes);
        public static PublicKey Pouch(PublicKey raid, PublicKey owner, byte k) => Find(Ids.Game, Encoding.UTF8.GetBytes("pouch"), raid.KeyBytes, owner.KeyBytes, new[] { k });
        public static PublicKey SessionTokenV2(PublicKey owner, PublicKey session) =>
            Find(Ids.SessionProgram, Encoding.UTF8.GetBytes("session_token_v2"), Ids.Game.KeyBytes, session.KeyBytes, owner.KeyBytes);
    }

    /// Raw readers for the few fields the client needs before full decoding exists (Phase 2 generates a C# client).
    public static class Layout
    {
        public const int ConfigRaidsCreated = 219;
        public const int RaidState = 49, RaidPlayerCount = 227, RaidPlayers = 228, RaidLootReady = 518, RaidTick = 664;
        public const int RaidMode = 48, RaidRules = 83, RaidPointsMode = 531, RaidCrateCount = 532;
        public const int RaidCrates = 533, RaidExits = 653, RaidDoors = 741;
        public const int RuleTickMs = 8, RuleExitsOpenTick = 21, RuleWalkSpeed = 28, RuleSprintSpeed = 30;
        public const int RuleStormWarnTicks = 17, RuleCollectorLockTicks = 92;
        public const int RuleRaidEndTick = 23, RuleCrateOpenTicks = 33, RuleExtractTicks = 34;
        public const int RuleInteractCm = 35, RuleExitRadiusCm = 37;
        public const int RaidPouches = 765, PouchPositionSize = 9, RaidExtractedMask = 910;
        public const int RaidStorm = 676, RaidCollector = 705;
        public const int MaxPlayers = 8, MaxCrates = 10;
        public const int RuleWeaponStats = 47, WeaponStatsSize = 9;
        public const int PlayerAimX = 83, PlayerAimY = 85, PlayerWeapons = 89, PlayerActive = 91, PlayerAmmo = 92;
        public const int PlayerReloading = 94, PlayerNextFire = 99;
        public const int PlayerStatus = 74, PlayerX = 75, PlayerY = 79, PlayerLastCounter = 103;
        public const int PlayerIsBot = 73;
        public const int PlayerIndex = 72, PlayerHealth = 87, PlayerArmour = 88, PlayerLastDamageTick = 121;
        public const int PlayerOpening = 131, PlayerOpenStart = 132, PlayerExtractExit = 136, PlayerExtractStart = 137;
        public const int BagItems = 72, BagSlots = 6, ItemSize = 10;
        public const int PlayerBagNonempty = 186;
        public const int PlayerSprinting = 116, PlayerLastHitBy = 125, PlayerDeathTick = 126, PlayerDeathCause = 130;
        public const int PlayerKills = 284, PlayerCratesOpened = 285, PlayerCollectorEscapes = 286;
        public const int LogKillCount = 40, LogKills = 41, KillSize = 9;
        public static ushort U16(byte[] d, int o) => BitConverter.ToUInt16(d, o);
        public static ulong U64(byte[] d, int o) => BitConverter.ToUInt64(d, o);
        public static uint U32(byte[] d, int o) => BitConverter.ToUInt32(d, o);
        public static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);
    }

    public enum RaidState : byte { Lobby = 0, Locking = 1, Ready = 2, Live = 3, Ended = 4, Settled = 5, Cancelled = 6 }

    public static class Ix
    {
        static readonly byte[] DiscJoinRaid = { 254, 133, 239, 75, 116, 28, 122, 208 };
        static readonly byte[] DiscFire = { 42, 28, 236, 248, 254, 215, 141, 181 };
        static readonly byte[] DiscWeaponAction = { 69, 216, 115, 216, 115, 101, 32, 126 };
        static readonly byte[] DiscInput = { 231, 19, 239, 55, 106, 142, 96, 112 };
        static readonly byte[] DiscCreateSessionV2 = { 223, 233, 108, 7, 65, 194, 235, 38 };
        static readonly byte[] DiscStartOpen = { 19, 239, 177, 194, 60, 255, 83, 91 };
        static readonly byte[] DiscFinishOpen = { 218, 195, 118, 58, 217, 243, 55, 64 };
        static readonly byte[] DiscStartExtract = { 95, 24, 108, 68, 98, 159, 115, 130 };
        static readonly byte[] DiscExtract = { 39, 1, 91, 107, 190, 175, 160, 48 };
        static readonly byte[] DiscToggleDoor = { 126, 201, 142, 21, 62, 110, 89, 154 };
        static readonly byte[] DiscUseItem = { 38, 85, 191, 23, 255, 151, 204, 199 };
        static readonly byte[] DiscDropItem = { 115, 155, 141, 193, 88, 244, 150, 66 };
        static readonly byte[] DiscPickupPouch = { 17, 149, 119, 135, 150, 78, 242, 134 };
        static readonly byte[] DiscPickupBody = { 108, 228, 156, 102, 82, 8, 9, 97 };

        /// gum `create_session_v2(top_up: Option<bool>, valid_until: Option<i64>, lamports: Option<u64>)`.
        public static TransactionInstruction CreateSessionV2(PublicKey owner, PublicKey session, long validUntilUnix, ulong topUpLamports)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(DiscCreateSessionV2);
            w.Write((byte)1); w.Write(true);
            w.Write((byte)1); w.Write(validUntilUnix);
            w.Write((byte)1); w.Write(topUpLamports);
            return new TransactionInstruction
            {
                ProgramId = Ids.SessionProgram.KeyBytes,
                Keys = new List<AccountMeta>
                {
                    AccountMeta.Writable(Pdas.SessionTokenV2(owner, session), false),
                    AccountMeta.Writable(session, true),
                    AccountMeta.Writable(owner, true),   // fee payer
                    AccountMeta.ReadOnly(owner, true),   // authority
                    AccountMeta.ReadOnly(Ids.Game, false),
                    AccountMeta.ReadOnly(Ids.System, false),
                },
                Data = ms.ToArray(),
            };
        }

        /// `join_raid(is_bot, session)`. Free Play: no entry fee, so the optional vault accounts are None
        /// (Anchor encodes None as the program id).
        public static TransactionInstruction JoinRaid(PublicKey raid, PublicKey owner, PublicKey session)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(DiscJoinRaid);
            w.Write(false);
            w.Write(session.KeyBytes);
            var none = AccountMeta.ReadOnly(Ids.Game, false);
            return new TransactionInstruction
            {
                ProgramId = Ids.Game.KeyBytes,
                Keys = new List<AccountMeta>
                {
                    AccountMeta.Writable(owner, true),
                    AccountMeta.Writable(raid, false),
                    AccountMeta.ReadOnly(Pdas.Config(), false),
                    AccountMeta.Writable(Pdas.Player(raid, owner), false),
                    AccountMeta.Writable(Pdas.Bag(raid, owner), false),
                    AccountMeta.Writable(Pdas.Pouch(raid, owner, 0), false),
                    AccountMeta.Writable(Pdas.Pouch(raid, owner, 1), false),
                    AccountMeta.ReadOnly(Ids.System, false),
                    none, none, none, none, none, none, none,
                },
                Data = ms.ToArray(),
            };
        }

        public static TransactionInstruction Cast(PublicKey raid, PublicKey owner, PublicKey session,
            PublicKey target, uint tick, short aimX, short aimY)
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            writer.Write(DiscFire);
            writer.Write(tick);
            writer.Write(aimX);
            writer.Write(aimY);
            return new TransactionInstruction
            {
                ProgramId = Ids.Game.KeyBytes,
                Keys = new List<AccountMeta>
                {
                    AccountMeta.ReadOnly(session, true),
                    AccountMeta.ReadOnly(raid, false),
                    AccountMeta.Writable(Pdas.RaidLog(raid), false),
                    AccountMeta.Writable(Pdas.Player(raid, owner), false),
                    target is null ? AccountMeta.ReadOnly(Ids.Game, false) : AccountMeta.Writable(target, false),
                    AccountMeta.ReadOnly(Pdas.SessionTokenV2(owner, session), false),
                },
                Data = bytes.ToArray(),
            };
        }

        public static TransactionInstruction SpellFocus(PublicKey raid, PublicKey owner, PublicKey session, bool swap) =>
            new()
            {
                ProgramId = Ids.Game.KeyBytes,
                Keys = new List<AccountMeta>
                {
                    AccountMeta.ReadOnly(session, true),
                    AccountMeta.ReadOnly(raid, false),
                    AccountMeta.Writable(Pdas.Player(raid, owner), false),
                    AccountMeta.ReadOnly(Pdas.SessionTokenV2(owner, session), false),
                },
                Data = new List<byte>(DiscWeaponAction) { swap ? (byte)1 : (byte)0 }.ToArray(),
            };

        public static TransactionInstruction StartInteraction(PublicKey raid, PublicKey owner, PublicKey session,
            bool extract, byte slot) => new()
        {
            ProgramId = Ids.Game.KeyBytes,
            Keys = new List<AccountMeta>
            {
                AccountMeta.ReadOnly(session, true),
                AccountMeta.ReadOnly(raid, false),
                AccountMeta.Writable(Pdas.Player(raid, owner), false),
                AccountMeta.ReadOnly(Pdas.SessionTokenV2(owner, session), false),
            },
            Data = new List<byte>(extract ? DiscStartExtract : DiscStartOpen) { slot }.ToArray(),
        };

        public static TransactionInstruction FinishOpen(PublicKey raid, PublicKey owner, PublicKey session, byte pouch) => new()
        {
            ProgramId = Ids.Game.KeyBytes,
            Keys = new List<AccountMeta>
            {
                AccountMeta.ReadOnly(session, true),
                AccountMeta.Writable(raid, false),
                AccountMeta.ReadOnly(Pdas.RaidSecret(raid), false),
                AccountMeta.Writable(Pdas.Player(raid, owner), false),
                AccountMeta.Writable(Pdas.Bag(raid, owner), false),
                AccountMeta.Writable(Pdas.Pouch(raid, owner, pouch), false),
                AccountMeta.ReadOnly(Pdas.SessionTokenV2(owner, session), false),
            },
            Data = new List<byte>(DiscFinishOpen) { pouch }.ToArray(),
        };

        public static TransactionInstruction Extract(PublicKey raid, PublicKey owner, PublicKey session) => new()
        {
            ProgramId = Ids.Game.KeyBytes,
            Keys = new List<AccountMeta>
            {
                AccountMeta.Writable(session, true),
                AccountMeta.ReadOnly(raid, false),
                AccountMeta.Writable(Pdas.Player(raid, owner), false),
                AccountMeta.Writable(Pdas.Bag(raid, owner), false),
                AccountMeta.ReadOnly(Pdas.SessionTokenV2(owner, session), false),
                AccountMeta.ReadOnly(Ids.Magic, false),
                AccountMeta.Writable(Ids.MagicContext, false),
            },
            Data = DiscExtract,
        };

        public static TransactionInstruction ToggleDoor(PublicKey raid, PublicKey owner, PublicKey session, byte door) =>
            RaidAction(raid, owner, session, DiscToggleDoor, true, null, new[] { door });

        public static TransactionInstruction UseItem(PublicKey raid, PublicKey owner, PublicKey session, byte slot) =>
            RaidAction(raid, owner, session, DiscUseItem, true, BagKeys(raid, owner), new[] { slot });

        public static TransactionInstruction DropItem(PublicKey raid, PublicKey owner, PublicKey session, byte slot, byte pouch) =>
            RaidAction(raid, owner, session, DiscDropItem, true, BagKeys(raid, owner, Pdas.Pouch(raid, owner, pouch)),
                new[] { slot, pouch });

        public static TransactionInstruction PickupPouch(PublicKey raid, PublicKey owner, PublicKey session,
            PublicKey source, byte index, byte pouch) =>
            RaidAction(raid, owner, session, DiscPickupPouch, true, BagKeys(raid, owner, Pdas.Pouch(raid, source, pouch)),
                new[] { index, pouch });

        public static TransactionInstruction PickupBody(PublicKey raid, PublicKey owner, PublicKey session, PublicKey victim) =>
            RaidAction(raid, owner, session, DiscPickupBody, false,
                BagKeys(raid, owner, Pdas.Player(raid, victim), Pdas.Bag(raid, victim)), Array.Empty<byte>());

        static IEnumerable<AccountMeta> BagKeys(PublicKey raid, PublicKey owner, params PublicKey[] additional)
        {
            yield return AccountMeta.Writable(Pdas.Bag(raid, owner), false);
            foreach (var key in additional) yield return AccountMeta.Writable(key, false);
        }

        static TransactionInstruction RaidAction(PublicKey raid, PublicKey owner, PublicKey session,
            byte[] discriminator, bool writeRaid, IEnumerable<AccountMeta> extra, byte[] args)
        {
            var keys = new List<AccountMeta>
            {
                AccountMeta.ReadOnly(session, true),
                writeRaid ? AccountMeta.Writable(raid, false) : AccountMeta.ReadOnly(raid, false),
                AccountMeta.Writable(Pdas.Player(raid, owner), false),
            };
            if (extra != null) keys.AddRange(extra);
            keys.Add(AccountMeta.ReadOnly(Pdas.SessionTokenV2(owner, session), false));
            var data = new List<byte>(discriminator);
            data.AddRange(args);
            return new TransactionInstruction { ProgramId = Ids.Game.KeyBytes, Keys = keys, Data = data.ToArray() };
        }

        /// `input(tick, counter, mx, my, sprint, aim_x, aim_y)`, signed by the session key.
        public static TransactionInstruction Input(PublicKey raid, PublicKey owner, PublicKey session, uint tick, ulong counter, short mx, short my, bool sprint, short aimX, short aimY)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(DiscInput);
            w.Write(tick); w.Write(counter); w.Write(mx); w.Write(my); w.Write(sprint); w.Write(aimX); w.Write(aimY);
            return new TransactionInstruction
            {
                ProgramId = Ids.Game.KeyBytes,
                Keys = new List<AccountMeta>
                {
                    AccountMeta.ReadOnly(session, true),
                    AccountMeta.ReadOnly(raid, false),
                    AccountMeta.Writable(Pdas.Player(raid, owner), false),
                    AccountMeta.ReadOnly(Pdas.SessionTokenV2(owner, session), false),
                },
                Data = ms.ToArray(),
            };
        }
    }
}
