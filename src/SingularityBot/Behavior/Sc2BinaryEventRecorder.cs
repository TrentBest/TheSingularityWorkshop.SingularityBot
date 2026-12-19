#nullable enable annotations

#nullable enable

using System.Buffers.Binary;
using System.Text;
using TheSingularityWorkshop.FSM_Serialization;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// One versioned, domain-owned event in the SC2 diagnostic timeline.
/// Field order and byte order are part of the local trace format.
/// </summary>
internal sealed class Sc2BinaryEventRecord : IBinarySerializable
{
    private const uint MaximumDetailsBytes = 1_048_576;

    public ulong Sequence { get; set; }
    public long UtcTicks { get; set; }
    public uint GameLoop { get; set; }
    public ushort EventType { get; set; }
    public ulong EntityTag { get; set; }
    public long ValueA { get; set; }
    public long ValueB { get; set; }
    public string Details { get; set; } = string.Empty;

    public void Pack(IBinaryStream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var details = Encoding.UTF8.GetBytes(Details ?? string.Empty);
        if (details.Length > MaximumDetailsBytes)
            throw new InvalidDataException("Diagnostic event details exceed the 1 MiB record limit.");

        Span<byte> fixedFields = stackalloc byte[46];
        BinaryPrimitives.WriteUInt64LittleEndian(fixedFields[0..8], Sequence);
        BinaryPrimitives.WriteInt64LittleEndian(fixedFields[8..16], UtcTicks);
        BinaryPrimitives.WriteUInt32LittleEndian(fixedFields[16..20], GameLoop);
        BinaryPrimitives.WriteUInt16LittleEndian(fixedFields[20..22], EventType);
        BinaryPrimitives.WriteUInt64LittleEndian(fixedFields[22..30], EntityTag);
        BinaryPrimitives.WriteInt64LittleEndian(fixedFields[30..38], ValueA);
        BinaryPrimitives.WriteInt64LittleEndian(fixedFields[38..46], ValueB);
        stream.Write(fixedFields);

        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(length, (uint)details.Length);
        stream.Write(length);
        stream.Write(details);
    }

    public void Unpack(IBinaryStream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Span<byte> fixedFields = stackalloc byte[46];
        ReadExactly(stream, fixedFields);
        Sequence = BinaryPrimitives.ReadUInt64LittleEndian(fixedFields[0..8]);
        UtcTicks = BinaryPrimitives.ReadInt64LittleEndian(fixedFields[8..16]);
        GameLoop = BinaryPrimitives.ReadUInt32LittleEndian(fixedFields[16..20]);
        EventType = BinaryPrimitives.ReadUInt16LittleEndian(fixedFields[20..22]);
        EntityTag = BinaryPrimitives.ReadUInt64LittleEndian(fixedFields[22..30]);
        ValueA = BinaryPrimitives.ReadInt64LittleEndian(fixedFields[30..38]);
        ValueB = BinaryPrimitives.ReadInt64LittleEndian(fixedFields[38..46]);

        Span<byte> length = stackalloc byte[4];
        ReadExactly(stream, length);
        var byteCount = BinaryPrimitives.ReadUInt32LittleEndian(length);
        if (byteCount > MaximumDetailsBytes)
            throw new InvalidDataException("Diagnostic event details exceed the 1 MiB record limit.");
        var details = new byte[(int)byteCount];
        ReadExactly(stream, details);
        Details = new UTF8Encoding(false, true).GetString(details);
    }
    private static void ReadExactly(IBinaryStream stream, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var bytesRead = stream.Read(buffer);
            if (bytesRead == 0)
                throw new EndOfStreamException("The binary event stream ended before a complete record field was read.");
            if (bytesRead < 0 || bytesRead > buffer.Length)
                throw new IOException($"The binary event stream returned an invalid read count ({bytesRead}).");
            buffer = buffer[bytesRead..];
        }
    }

}

/// <summary>
/// Appends a compact binary event timeline. Diagnostics failures never escape
/// into the SC2 decision loop.
/// </summary>
internal sealed class Sc2BinaryEventRecorder : IDisposable
{
    private const ushort FormatVersion = 1;
    private const ushort FrameSummary = 1;
    private const ushort BuildJobSnapshot = 2;
    private const ushort MarineDecision = 3;
    private const ushort SubmittedAction = 4;
    private const ushort ActionResult = 5;
    private const ushort UnitSnapshot = 6;
    private const ushort EconomySnapshot = 7;

    private FileStream _file;
    private StreamBinaryStream _stream;
    private ulong _sequence;
    private string _path;

    public void Start(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            _path = Path.Combine(directory, $"sc2-events-{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}.bin");
            _file = new FileStream(_path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            _stream = new StreamBinaryStream(_file);
            Span<byte> header = stackalloc byte[8];
            header[0] = (byte)'S'; header[1] = (byte)'C'; header[2] = (byte)'2'; header[3] = (byte)'T';
            BinaryPrimitives.WriteUInt16LittleEndian(header[4..6], FormatVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(header[6..8], 0);
            _stream.Write(header);
            _stream.Flush();
            Console.WriteLine($"[Diagnostics] Binary event timeline: {_path}");
        }
        catch (Exception exception)
        {
            Disable(exception);
        }
    }

    public void RecordFrame(uint gameLoop, uint minerals, uint foodUsed, uint foodCap, int unitCount, int actionCount)
    {
        Write(FrameSummary, 0, minerals, foodUsed,
            $"foodCap={foodCap};units={unitCount};actions={actionCount}", gameLoop);
    }

    public void RecordBuildJob(BuildJobContext job, uint gameLoop)
    {
        var status = job.IsCompleted ? "Completed" : job.IsFailed ? "Failed" :
            job.IsExecuting ? "Executing" : job.IsAssigned ? "Assigned" : "Queued";
        Write(BuildJobSnapshot, job.ResultUnitTag ?? 0, job.Id,
            (long)Math.Round(job.Progress * 1000f),
            $"kind={job.BuildableKind};status={status};worker={job.WorkerTag};producer={job.ProducerTag};created={job.CreatedAtGameLoop};lastObserved={job.LastObservedGameLoop};failure={job.FailureReason}",
            gameLoop);
    }

    public void RecordMarineDecision(uint gameLoop, ulong marineTag, ulong targetTag, string decision)
    {
        Write(MarineDecision, marineTag, unchecked((long)targetTag), 0, decision, gameLoop);
    }

    public void RecordAction(uint gameLoop, SC2APIProtocol.Action action)
    {
        var command = action?.ActionRaw?.UnitCommand;
        if (command is null) return;
        Write(SubmittedAction, command.UnitTags.Count > 0 ? command.UnitTags[0] : 0,
            command.AbilityId, command.UnitTags.Count,
            $"units={string.Join(';', command.UnitTags)};targetTag={command.TargetUnitTag};targetPos={command.TargetWorldSpacePos?.X},{command.TargetWorldSpacePos?.Y}",
            gameLoop);
    }

    public void RecordActionResult(uint gameLoop, int index, uint abilityId, string result)
    {
        Write(ActionResult, 0, index, abilityId, result, gameLoop);
    }

    /// <summary>Records a race-neutral controller decision or external result.</summary>
    public void RecordDecision(uint gameLoop, string eventName, string details)
    {
        if (string.IsNullOrWhiteSpace(eventName))
            throw new ArgumentException("A diagnostic event name is required.", nameof(eventName));
        Write(8, 0, 0, 0, $"event={eventName};{details}", gameLoop);
    }

    /// <summary>
    /// Captures the race-specific unit and structure census alongside the
    /// controller state. This keeps non-Terran execution observable as well.
    /// </summary>
    public void RecordRaceSnapshot(
        NormalizedObservation observation,
        SC2APIProtocol.Race race,
        string modeId,
        string controllerState,
        int proposedActionCount)
    {
        ArgumentNullException.ThrowIfNull(observation);
        Write(9, 0, (long)race, proposedActionCount,
            $"race={race};mode={modeId};controller={controllerState};" +
            $"probes={Count(observation, "Probe")};drones={Count(observation, "Drone")};" +
            $"overlords={Count(observation, "Overlord")};pylons={Count(observation, "Pylon")};" +
            $"gateways={Count(observation, "Gateway")};zealots={Count(observation, "Zealot")};" +
            $"stalkers={Count(observation, "Stalker")};nexuses={Count(observation, "Nexus")};" +
            $"larvae={Count(observation, "Larva")};hatcheries={Count(observation, "Hatchery")};" +
            $"spawningPools={Count(observation, "SpawningPool")};zerglings={Count(observation, "Zergling")};" +
            $"scvs={Count(observation, "SCV")};marines={Count(observation, "Marine")};" +
            $"overlordTransports={Count(observation, "OverlordTransport")};overseers={Count(observation, "Overseer")};queens={Count(observation, "Queen")};" +
            $"banelings={Count(observation, "Baneling")};roaches={Count(observation, "Roach")};ravagers={Count(observation, "Ravager")};" +
            $"hydralisks={Count(observation, "Hydralisk")};lurkers={Count(observation, "Lurker")};mutalisks={Count(observation, "Mutalisk")};" +
            $"corruptors={Count(observation, "Corruptor")};broodLords={Count(observation, "BroodLord")};vipers={Count(observation, "Viper")};" +
            $"infestors={Count(observation, "Infestor")};swarmHosts={Count(observation, "SwarmHost")};ultralisks={Count(observation, "Ultralisk")};eggs={Count(observation, "Egg")};" +
            $"lairs={Count(observation, "Lair")};hives={Count(observation, "Hive")};extractors={Count(observation, "Extractor")};" +
            $"evolutionChambers={Count(observation, "EvolutionChamber")};roachWarrens={Count(observation, "RoachWarren")};banelingNests={Count(observation, "BanelingNest")};" +
            $"hydraliskDens={Count(observation, "HydraliskDen")};infestationPits={Count(observation, "InfestationPit")};spires={Count(observation, "Spire")};" +
            $"greaterSpires={Count(observation, "GreaterSpire")};ultraliskCaverns={Count(observation, "UltraliskCavern")};" +
            $"nydusNetworks={Count(observation, "NydusNetwork")};nydusCanals={Count(observation, "NydusCanal")};" +
            $"spineCrawlers={Count(observation, "SpineCrawler")};sporeCrawlers={Count(observation, "SporeCrawler")};" +
            $"creepTumors={Count(observation, "CreepTumor") + Count(observation, "CreepTumorBurrowed") + Count(observation, "CreepTumorQueen")}",
            observation.GameLoop);
    }

    public void RecordEconomySnapshot(NormalizedObservation observation, int activeBuildJobs)
    {
        Write(EconomySnapshot, 0, observation.Minerals, observation.Vespene,
            $"foodUsed={observation.FoodUsed};foodCap={observation.FoodCap};scvs={Count(observation, "SCV")};probes={Count(observation, "Probe")};drones={Count(observation, "Drone")};" +
            $"marines={Count(observation, "Marine")};barracks={Count(observation, "Barracks")};factories={Count(observation, "Factory")};starports={Count(observation, "Starport")};" +
            $"engineeringBays={Count(observation, "EngineeringBay")};armories={Count(observation, "Armory")};ghostAcademies={Count(observation, "GhostAcademy")};fusionCores={Count(observation, "FusionCore")};" +
            $"bunkers={Count(observation, "Bunker")};missileTurrets={Count(observation, "MissileTurret")};depots={Count(observation, "SupplyDepot") + Count(observation, "SupplyDepotLowered")};" +
            $"commandCenters={Count(observation, "CommandCenter")};orbitals={Count(observation, "OrbitalCommand")};refineries={Count(observation, "Refinery")};" +
            $"hatcheries={Count(observation, "Hatchery")};lairs={Count(observation, "Lair")};hives={Count(observation, "Hive")};larvae={Count(observation, "Larva")};eggs={Count(observation, "Egg")};" +
            $"queens={Count(observation, "Queen")};overlords={Count(observation, "Overlord")};overlordTransports={Count(observation, "OverlordTransport")};overseers={Count(observation, "Overseer")};" +
            $"zerglings={Count(observation, "Zergling")};spawningPools={Count(observation, "SpawningPool")};extractors={Count(observation, "Extractor")};" +
            $"roachWarrens={Count(observation, "RoachWarren")};hydraliskDens={Count(observation, "HydraliskDen")};nydusNetworks={Count(observation, "NydusNetwork")};nydusCanals={Count(observation, "NydusCanal")};" +
            $"spineCrawlers={Count(observation, "SpineCrawler")};sporeCrawlers={Count(observation, "SporeCrawler")};" +
            $"creepTumors={Count(observation, "CreepTumor") + Count(observation, "CreepTumorBurrowed") + Count(observation, "CreepTumorQueen")};activeBuildJobs={activeBuildJobs}", observation.GameLoop);
    }

    public void RecordUnitSnapshots(NormalizedObservation observation)
    {
        foreach (var unit in observation.Units.Where(unit => unit.IsLiveVisible))
        {
            var orders = string.Join("|", unit.Orders.Select(order =>
                $"{order.AbilityId}:{order.TargetUnitTag?.ToString() ?? ""}:{order.TargetPositionX?.ToString("F1") ?? ""}:{order.TargetPositionY?.ToString("F1") ?? ""}"));
            Write(UnitSnapshot, unit.Tag, unit.UnitTypeId,
                (long)Math.Round(unit.Health * 1000f),
                $"kind={unit.UnitKind};alliance={unit.Alliance};x={unit.PositionX:F2};y={unit.PositionY:F2};healthMax={unit.HealthMax:F1};shield={unit.Shield:F1};buildProgress={unit.BuildProgress:F4};energy={unit.Energy:F1};cooldown={unit.WeaponCooldownRemaining:F2};flying={unit.IsFlying};cargo={unit.HasCargo};orders={orders}",
                observation.GameLoop);
        }
    }

    private static int Count(NormalizedObservation observation, string kind) =>
        observation.Units.Count(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            unit.UnitKind.Equals(kind, StringComparison.OrdinalIgnoreCase));

    private void Write(ushort eventType, ulong entityTag, long valueA, long valueB, string details, uint gameLoop)
    {
        if (_stream is null) return;
        try
        {
            var record = new Sc2BinaryEventRecord
            {
                Sequence = ++_sequence,
                UtcTicks = DateTime.UtcNow.Ticks,
                GameLoop = gameLoop,
                EventType = eventType,
                EntityTag = entityTag,
                ValueA = valueA,
                ValueB = valueB,
                Details = details ?? string.Empty
            };
            record.Pack(_stream);
            _stream.Flush();
        }
        catch (Exception exception)
        {
            Disable(exception);
        }
    }

    private void Disable(Exception exception)
    {
        Console.WriteLine($"[Diagnostics] Binary event recorder disabled after error: {exception.Message}");
        try { _stream?.Dispose(); } catch { }
        _stream = null;
        _file = null;
    }

    public void Dispose()
    {
        try { _stream?.Flush(); } catch { }
        try { _stream?.Dispose(); } catch { }
        _stream = null;
        _file = null;
        if (_path is not null)
            Console.WriteLine($"[Diagnostics] Binary event timeline saved: {_path} ({_sequence} records).");
    }
}
