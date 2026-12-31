using System.Runtime.InteropServices;
using System.Security.Cryptography;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.UserMessages;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    // RERL IDs from maps/ze_last_man_standing_p.vpk. CP17 selects the atlas frame and caption lifetime.
    private const int ObjectiveIndex = 4, ObjectiveSlot = 6;
    // Stage 5 assigns the four channels in this vertical order. Each live,
    // unlocked button represents a pending sync, even after another one finishes.
    private static readonly (string Id, string Direction, int Frame)[] Generators =
    [
        ("237", "west", 14), ("348", "east", 11), ("356", "south", 13), ("435", "north", 12)
    ];
    private readonly CHandle<CBaseButton>?[] generatorButtons = new CHandle<CBaseButton>?[Generators.Length];

    private static int ClockSlot(int index) => index < ObjectiveIndex ? index : ObjectiveSlot + index - ObjectiveIndex;

    private static readonly (string Name, string Path, ulong Id)[] ClockEffects =
    [
        ("gametext_countdowntext", "countdown_text/countdowntext", 0x2173c9a3816699c5),
        ("gametext_countdown10", "countdown/countdown_10", 0x97f833b350b6a470),
        ("gametext_countdown1", "countdown/countdown_1", 0x3969db42fa227f87),
        ("gametext_totaldestruction", "totaldestruction/totaldestruction", 0xe376791cde578b9d),
        ("gametext_objectives", "objectives/objectives", 0x838cf581ff034f6a)
    ];

    // The glow entities retain all map I/O. Do not detach a 6969-second sprite with Kill.
    private readonly CHandle<CEnvParticleGlow>?[] clockSources = new CHandle<CEnvParticleGlow>?[ClockEffects.Length];
    private readonly int[] clockSent = new int[ObjectiveIndex + Generators.Length];
    private bool HasObjectiveOverlay => clockBound && clockSources[ObjectiveIndex]?.Value is { IsValid: true };
    private readonly HashSet<uint> clockViewers = [];
    private int clockCaption = -1, clockStart = -1, clockSeconds, nextClockTick;
    private bool clockBound;
    private int queuedObjectiveFrame, objectiveQueuedAt = -1;
    private readonly ClockWire clockWire = new();

    // Keep the question addressable after the button pedestal finishes rising.
    private const int QuestionSlot = 4, AnswerSlot = 5;
    private int choiceSlot = -1, choiceGeneration;
    private readonly HashSet<uint> choiceViewers = [];

    private void SetChoiceTitle(int frame = -1)
    {
        if (choiceSlot < 0 && frame < 0) return;
        var previous = new RecipientFilter();
        var current = new RecipientFilter();
        foreach (var player in Utilities.GetPlayers())
        {
            if (!player.IsValid || player.IsBot || player.IsHLTV || player.Connected != PlayerConnectedState.Connected) continue;
            if (choiceViewers.Contains(player.EntityHandle.Raw)) previous.Add(player);
            if (frame >= 0) current.Add(player);
        }
        if (choiceSlot >= 0) clockWire.Destroy(choiceSlot, previous);
        choiceSlot = -1;
        choiceViewers.Clear();
        if (current.Count == 0) return;

        choiceSlot = frame == 1 ? QuestionSlot : AnswerSlot;
        foreach (var player in current) choiceViewers.Add(player.EntityHandle.Raw);
        // RERL core2 (blue) and core (question/red). Both have a fixed five-second lifetime.
        ulong effect = frame == 4 ? 0x50f42da8f6a2c525UL : 0x6be389038e33d96bUL;
        clockWire.Show(choiceSlot, frame, 5, current, true, effect);
        int generation = ++choiceGeneration;
        AddTimer(5f, () =>
        {
            if (loaded && choiceGeneration == generation) SetChoiceTitle();
        }, CounterStrikeSharp.API.Modules.Timers.TimerFlags.STOP_ON_MAPCHANGE);
    }

    private void LoadCountdownTitles()
    {
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            ClearCountdownTitles();
            if (Server.MapName == Map) Server.NextFrame(BindCountdownTitles);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundEnd>((_, _) =>
        {
            ClearCountdownTitles();
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnMapEnd>(() => ResetClockState());
        if (Server.MapName == Map) Server.NextFrame(BindCountdownTitles);

        for (int i = 0; i < 4; i++)
        {
            int frame = i;
            RegisterOutput("logic_case", $"OnCase{i + 1:00}", (_, _, _, caller, _, _) =>
            {
                if (!clockBound || caller is not { IsValid: true }) return HookResult.Continue;
                // Stage 5 fires both selectors in the same tick, then a new 20 at the first zero.
                if (caller.Entity?.Name == "Glocal_Message_Selector")
                    StartClock(frame == 3 ? 40 : 80, frame);
                else if (caller.Entity?.Name == "gametext_countdown_case")
                    StartClock((frame + 1) * 20, -1);
                return HookResult.Continue;
            });
        }
        RegisterOutput("logic_relay", "OnTrigger", (_, _, _, caller, _, _) =>
        {
            if (clockBound && caller?.Entity?.Name == "stage_1_open_doors") CancelClock();
            return HookResult.Continue;
        });
        RegisterOutput("func_button", "OnDamaged", (_, _, _, caller, _, _) =>
        {
            if (clockBound && caller?.Entity?.Name == "stage_4_end_button_protection") CancelClock();
            return HookResult.Continue;
        });
        RegisterListener<Listeners.CheckTransmit>(clients =>
        {
            if (!clockBound) return;
            foreach (var h in clockSources)
                if (h?.Value is { IsValid: true } p)
                    foreach (var (info, player) in clients)
                        if (player is { IsValid: true, IsBot: false, IsHLTV: false })
                            info.TransmitEntities.Remove(p);
        });
        RegisterListener<Listeners.OnServerPostEntityThink>(UpdateCountdownTitles);
        LoadSupportObjectiveClearGuards();
    }

    private void LoadSupportObjectiveClearGuards()
    {
        var redirected = new Dictionary<nint, (nint Connection, EntityIOTargetType_t Type, uint Target)>();
        HookClear("func_button", "OnPressed");
        HookClear("logic_relay", "OnTrigger");

        void HookClear(string className, string outputName)
        {
            RegisterOutput(className, outputName, (output, _, _, caller, _, _) =>
            {
                if (!HasObjectiveOverlay || caller is not { IsValid: true })
                    return HookResult.Continue;
                var name = caller.Entity?.Name;
                if (name is not ("stage_5_lower_door_button_1" or "stage_5_lower_door_button_5" or
                    "stage_5_lower_door_button_7" or "stage_5_lower_reinforcements_die" or
                    "stage_5_lower_reinforcements_die4" or "stage_5_lower_reinforcements_die6"))
                    return HookResult.Continue;

                int frame = (name, caller.As<CBaseEntity>().UniqueHammerID) switch
                {
                    ("stage_5_lower_door_button_1", "915") or ("stage_5_lower_reinforcements_die", "917") => 10,
                    ("stage_5_lower_door_button_5", "926") or ("stage_5_lower_reinforcements_die4", "928") => 8,
                    ("stage_5_lower_door_button_7", "937") or ("stage_5_lower_reinforcements_die6", "939") => 9,
                    _ => -1
                };
                int selected = objectiveQueuedAt >= 0 && Server.TickCount - objectiveQueuedAt <= 2
                    ? queuedObjectiveFrame : (int)clockSources[ObjectiveIndex]!.Value!.AlphaScale;
                if (frame < 0 || frame == selected)
                    return HookResult.Continue;

                for (var link = output.Connections; link is { Handle: not 0 }; link = link.Next)
                {
                    var desc = new EntityIOConnectionDesc_t(link.Handle);
                    if (desc.TargetDesc != ClockEffects[ObjectiveIndex].Name ||
                        !string.Equals(desc.TargetInput, "FireUser4", StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Redirect just this clear while the engine dispatches the door or timeout output.
                    // A one-shot timeout clear is consumed by this dispatch.
                    // Only a reusable door connection can be restored after the output.
                    if (desc.TimesToFire != 1)
                        redirected[output.Handle] = (link.Handle, desc.TargetType, desc.Target.Raw);
                    desc.TargetType = EntityIOTargetType_t.ENTITY_IO_TARGET_EHANDLE;
                    desc.Target.Raw = uint.MaxValue;
                    break;
                }
                return HookResult.Continue;
            });
            RegisterOutput(className, outputName, (output, _, _, _, _, _) =>
            {
                if (!redirected.Remove(output.Handle, out var original))
                    return HookResult.Continue;

                // A one-shot connection may already have been removed by the engine.
                for (var link = output.Connections; link is { Handle: not 0 }; link = link.Next)
                {
                    if (link.Handle != original.Connection) continue;
                    var desc = new EntityIOConnectionDesc_t(link.Handle);
                    desc.Target.Raw = original.Target;
                    desc.TargetType = original.Type;
                    break;
                }
                return HookResult.Continue;
            }, HookMode.Post);
        }
    }

    private void BindCountdownTitles()
    {
        if (!loaded || Server.MapName != Map || clockBound || !clockWire.Open()) return;
        for (int i = 0; i < ClockEffects.Length; i++)
        {
            var (name, path, _) = ClockEffects[i];
            CHandle<CBaseEntity>? h = null;
            var source = FindEntity("env_particle_glow", name, ref h)?.As<CEnvParticleGlow>();
            // Preload 5 removes the total destruction timer, including its selector.
            if (i == 3 && source == null) continue;
            if (i == ObjectiveIndex && (source?.UniqueHammerID != "13241" ||
                source.EffectName != $"particles/overlays/{path}.vpcf")) continue;
            if (source == null || source.EffectName != $"particles/overlays/{path}.vpcf") return;
            clockSources[i] = new(source.EntityHandle.Raw);
        }
        Array.Fill(clockSent, -1);
        clockBound = true;
        if (HasObjectiveOverlay) BindGeneratorButtons();
        if (clockSources[0]?.Value is { IsValid: true, Active: true } caption &&
            caption.RadiusScale is 41 or 81 && caption.AlphaScale is >= 0 and <= 3)
        {
            int left = (int)caption.RadiusScale - 1 - (int)Math.Max(0, Server.CurrentTime - caption.StartTime);
            if (left > 0) StartClock(left, (int)caption.AlphaScale);
        }
    }

    private void BindGeneratorButtons()
    {
        foreach (var button in Utilities.FindAllEntitiesByDesignerName<CBaseButton>("func_button"))
        {
            if (!button.IsValid || button.Entity?.Name is not { } name ||
                !name.StartsWith("stage_5_top_sync_button_", StringComparison.Ordinal)) continue;
            for (int i = 0; i < Generators.Length; i++)
            {
                var (id, direction, _) = Generators[i];
                if (button.UniqueHammerID == id && name == "stage_5_top_sync_button_" + direction)
                    generatorButtons[i] = new(button.EntityHandle.Raw);
            }
        }
    }

    private void StartClock(int seconds, int caption)
    {
        int tick = Server.TickCount;
        if (caption >= 0 || seconds != clockSeconds || tick - clockStart > 1)
            clockCaption = caption;
        clockStart = tick;
        clockSeconds = seconds;
        nextClockTick = tick;
    }

    private void CancelClock()
    {
        clockStart = clockCaption = -1;
        nextClockTick = 0;
    }

    private void ResetClockState()
    {
        choiceSlot = -1;
        choiceViewers.Clear();
        objectiveQueuedAt = -1;
        clockBound = false;
        CancelClock();
        Array.Clear(clockSources);
        Array.Clear(generatorButtons);
        Array.Fill(clockSent, -1);
        clockViewers.Clear();
    }

    private void ClearCountdownTitles()
    {
        SetChoiceTitle();
        if (clockBound && clockViewers.Count != 0)
        {
            var users = new RecipientFilter();
            foreach (var player in Utilities.GetPlayers())
                if (player.IsValid && clockViewers.Contains(player.EntityHandle.Raw)) users.Add(player);
            for (int i = 0; i < clockSent.Length; i++)
                if (clockSent[i] >= 0) clockWire.Destroy(ClockSlot(i), users);
        }
        ResetClockState();
    }

    private void UpdateCountdownTitles()
    {
        if (!clockBound || Server.TickCount < nextClockTick) return;
        int tick = Server.TickCount;
        int left = clockStart < 0 ? -1 : clockSeconds - (int)((tick - clockStart) * Server.TickInterval);
        if (left < 0) CancelClock();
        int total = clockSources[3]?.Value is { IsValid: true, Active: true, AlphaScale: >= 0 and < 18 } p
            ? (int)p.AlphaScale : -1;
        // Read the final map state. Some buttons clear the old objective and select
        // its replacement in one tick, with Start queued 0.02s after frame selection.
        int objective = clockSources[ObjectiveIndex]?.Value is { IsValid: true, Active: true, AlphaScale: >= 0 and < 16 } goal
            ? (int)goal.AlphaScale : -1;
        Span<int> frames = stackalloc int[clockSent.Length];
        frames.Fill(-1);
        frames[0] = clockCaption;
        frames[1] = left < 0 ? -1 : left / 10;
        frames[2] = left < 0 ? -1 : left % 10;
        frames[3] = total;

        // The native emitter has only one frame. A successful sync removes its
        // own button but stops that shared emitter for every direction.
        int row = ObjectiveIndex;
        if (!generatorObjectivesClosed && HasObjectiveOverlay)
        {
            for (int i = 0; i < generatorButtons.Length; i++)
                if (generatorButtons[i]?.Value is { IsValid: true, Locked: false })
                    frames[row++] = Generators[i].Frame;
        }
        if (row == ObjectiveIndex && !IsGeneratorObjective(objective))
            frames[ObjectiveIndex] = objective;
        bool active = left >= 0 || total >= 0 || frames[ObjectiveIndex] >= 0;
        bool changed = !frames.SequenceEqual(clockSent);
        nextClockTick = tick + 4;
        if (!changed && (!active || tick % 32 >= 4)) return;

        var current = new RecipientFilter();
        var joining = new RecipientFilter();
        var next = new HashSet<uint>();
        foreach (var player in Utilities.GetPlayers())
        {
            if (!player.IsValid || player.IsBot || player.IsHLTV || player.Connected != PlayerConnectedState.Connected) continue;
            uint handle = player.EntityHandle.Raw;
            next.Add(handle);
            (clockViewers.Contains(handle) ? current : joining).Add(player);
        }
        for (int i = 0; i < frames.Length; i++)
        {
            int frame = frames[i];
            int slot = ClockSlot(i);
            var effect = ClockEffects[Math.Min(i, ObjectiveIndex)];
            if (frame != clockSent[i])
            {
                if (frame < 0) clockWire.Destroy(slot, current);
                else clockWire.Show(slot, frame, left + 1, current, clockSent[i] < 0, effect.Id);
                clockSent[i] = frame;
            }
            if (frame >= 0) clockWire.Show(slot, frame, left + 1, joining, true, effect.Id);
        }
        clockViewers.Clear();
        if (active) clockViewers.UnionWith(next);
    }

    // CSS 1.0.381 only sets scalar fields. Parse nested particle messages with the matching
    // engine reader. Never call DebugString on the vector messages (shutdown crash).
    private sealed class ClockWire
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate nint Factory([MarshalAs(UnmanagedType.LPStr)] string name, nint status);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte ReadNet(nint net, ref Bits buf, nint msg);
        [StructLayout(LayoutKind.Sequential)]
        private struct Bits
        {
            public nint Data;
            public int Bytes, Length, Position;
            public nint Description;
            public int Overflow;
        }

        private ReadNet? read;
        private nint net;
        private bool checkedBuild;
        private const int ParticleManager = 145;

        public bool Open()
        {
            if (checkedBuild) return read != null;
            checkedBuild = true;
            if (!OperatingSystem.IsLinux() || IntPtr.Size != 8) return false;
            string path = Path.Combine(Server.GameDirectory, "bin/linuxsteamrt64/libnetworksystem.so");
            string css = Path.Combine(Server.GameDirectory, "csgo/addons/counterstrikesharp/bin/linuxsteamrt64/counterstrikesharp.so");
            static string Digest(string file)
            {
                using var f = File.OpenRead(file);
                return Convert.ToHexString(SHA256.HashData(f));
            }
            if (!File.Exists(path) || !File.Exists(css) ||
                Digest(path) != "C8581E9699ADD928EE3CB6D618DACB0036152FCF90A84E7007355BD14F52711A" ||
                Digest(css) != "25EBEEC1A6A7C1D37E7FC759F11A9B03182672F51D7CA5F241DAB8B99E8F859C" ||
                UserMessage.FindIdByName("CUserMsg_ParticleManager") != ParticleManager)
            {
                Console.WriteLine("[ZeLmsFix] Unverified particle message build, keeping native countdowns.");
                return false;
            }
            var lib = NativeLibrary.Load(path);
            try
            {
                var factory = Marshal.GetDelegateForFunctionPointer<Factory>(NativeLibrary.GetExport(lib, "CreateInterface"));
                net = factory("NetworkMessagesVersion001", 0);
                if (net == 0) return false;
                read = Marshal.GetDelegateForFunctionPointer<ReadNet>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(net), 3 * IntPtr.Size));
                return true;
            }
            finally { NativeLibrary.Free(lib); }
        }

        public void Show(int slot, int frame, int life, RecipientFilter users, bool create, ulong effect)
        {
            if (users.Count == 0) return;
            if (create)
            {
                Send(slot, users, 0, [34, 11, 9, .. BitConverter.GetBytes(effect), 16, (byte)ParticleAttachment_t.PATTACH_WORLDORIGIN]);
                // A half turn about X flips local Y only in the screen plane.
                // Positive local X is screen-left (objectives and the tens digit).
                // Keep the 15px short timer adjustment and the map's 3% row gap.
                float offsetY = slot < 3 ? -15f * 200f / 1080f : -6f * Math.Max(0, slot - ObjectiveSlot);
                Send(slot, users, 27, [242, 1, 41, 8, 0, 18, 15,
                    13, 0, 0, 0, 0, 21, .. BitConverter.GetBytes(offsetY), 29, 0, 0, 0, 0,
                    26, 20, 13, 0, 0, 128, 63, 21, 0, 0, 0, 0, 29, 0, 0, 0, 0, 37, 0, 0, 0, 0]);
            }
            Point(slot, users, 17, frame, slot == 0 ? life : 1, 1);
        }

        private void Point(int slot, RecipientFilter users, byte cp, float x, float y, float z) =>
            Send(slot, users, 27, [242, 1, 19, 8, cp, 18, 15, 13, .. BitConverter.GetBytes(x),
                21, .. BitConverter.GetBytes(y), 29, .. BitConverter.GetBytes(z)]);

        public void Destroy(int slot, RecipientFilter users)
        {
            if (users.Count == 0) return;
            Send(slot, users, 7, [42, 2, 8, 1]);
            Send(slot, users, 9, [26, 0]);
        }

        private void Send(int slot, RecipientFilter users, byte kind, byte[] body)
        {
            // CUserMsg_ParticleManager type, index (700..706), then its typed submessage.
            byte[] data = [(byte)(5 + body.Length), 8, kind, 16, (byte)(188 + slot), 5, .. body];
            using var msg = UserMessage.FromId(ParticleManager);
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                Bits b = new() { Data = pin.AddrOfPinnedObject(), Bytes = data.Length, Length = data.Length * 8 };
                if (read!(net, ref b, Marshal.ReadIntPtr(msg.Handle)) == 0 || b.Overflow != 0 || b.Position != b.Length ||
                    msg.ReadUInt("index") != 700 + slot || msg.ReadInt("type") != kind)
                    throw new InvalidOperationException("Invalid LMS particle message");
            }
            finally { pin.Free(); }
            msg.Send(users);
        }
    }
}
