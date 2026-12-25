// oheligs-mapping-tricks-start: fork-owned network contract for the sandbox map validation client and server.
// Merge context: update both MapValidationSystem implementations and the window when changing these messages.
using Robust.Shared.Serialization;
using Content.Shared.Atmos;

namespace Content.Shared._Starlight.MapValidation;

public static class MapValidationDefaults
{
    public const string DoorTile = "FloorTechMaintDark";
}

[Serializable, NetSerializable]
public sealed class RequestMapValidationEvent(
    bool ignoreMaintenance,
    bool ignoreExternalAirlocks,
    bool ignoreBasicAirlocks,
    bool ignoreMaintenanceAirlocks,
    bool ignoreHighSecurityAirlocks,
    string doorTile,
    bool ignoreSmesBanks = false,
    bool ignoreDoorFirelocks = false) : EntityEventArgs
{
    public bool IgnoreMaintenance = ignoreMaintenance;
    public bool IgnoreExternalAirlocks = ignoreExternalAirlocks;
    public bool IgnoreBasicAirlocks = ignoreBasicAirlocks;
    public bool IgnoreMaintenanceAirlocks = ignoreMaintenanceAirlocks;
    public bool IgnoreHighSecurityAirlocks = ignoreHighSecurityAirlocks;
    public string DoorTile = doorTile;
    public bool IgnoreSmesBanks = ignoreSmesBanks;
    public bool IgnoreDoorFirelocks = ignoreDoorFirelocks;
}

[Serializable, NetSerializable]
public sealed class MapValidationResultEvent(
    MapValidationStatus status,
    bool incompleteRooms,
    List<MapValidationIssue> issues) : EntityEventArgs
{
    public MapValidationStatus Status = status;
    public bool IncompleteRooms = incompleteRooms;
    public List<MapValidationIssue> Issues = issues;
}

[Serializable, NetSerializable]
public enum MapValidationStatus : byte
{
    Success,
    NoMap,
    Denied,
    TeleportFailed,
    InvalidGrid,
    InvalidTile,
    FixFailed,
}

[Serializable, NetSerializable]
public enum MapValidationIssueKind : byte
{
    Alarm,
    AirlockFirelock,
    ExcessAlarmLinks,
    WallTile,
    DoorTile,
    WindowTile,
    WindowEntity,
    Power,
    Duplicate,
    DeviceName,
    Pipes,
    Docking,
    MisplacedItem,
}

[Serializable, NetSerializable]
public enum MapValidationDockingIssue : byte
{
    MissingHighVoltage,
    MissingQuaternaryGate,
    WrongQuaternaryGate,
    MissingQuinaryGate,
    WrongQuinaryGate,
    ExtraGates,
}

[Serializable, NetSerializable]
public enum MapValidationPipeIssue : byte
{
    Disconnected,
    VentOnWaste,
    ScrubberOnDistribution,
    MixedNetwork,
    WrongFreezerVariant,
    MissingConnections,
}

[Serializable, NetSerializable]
public enum MapValidationAlarmIssue : byte
{
    None,
    AutoModeSpecialDevice,
}

[Serializable, NetSerializable]
public enum MapValidationPlacementIssue : byte
{
    Door,
    NoSupport,
    InsideWall,
}

[Serializable, NetSerializable]
public enum MapValidationNameIssue : byte
{
    Missing,
    Default,
    Duplicate,
    DefaultAndDuplicate,
}

[Serializable, NetSerializable]
public enum MapValidationPowerIssue : byte
{
    NoNearbyProvider,
    NoLowVoltageSource,
    NoMediumVoltageSource,
    NoHighVoltageSource,
}

[Serializable, NetSerializable]
public sealed class MapValidationIssue(
    NetEntity entity,
    string name,
    string grid,
    int x,
    int y,
    int airAlarms,
    int fireAlarms,
    int requiredFireAlarms,
    bool firelock,
    MapValidationIssueKind kind = MapValidationIssueKind.Alarm,
    bool glassDoor = false,
    bool missingFirelock = false,
    bool wrongFirelock = false,
    List<MapValidationAlarmLink>? linkedAlarms = null,
    string detail = "",
    string expected = "",
    bool wrongTile = false,
    bool missingGrille = false,
    MapValidationPowerIssue powerIssue = default,
    MapValidationNameIssue nameIssue = default,
    bool unlinkedAlarm = false,
    NetEntity? gridEntity = null,
    MapValidationPipeIssue pipeIssue = default,
    MapValidationAlarmIssue alarmIssue = default,
    PipeDirection missingPipeDirections = PipeDirection.None,
    MapValidationDockingIssue dockingIssue = default,
    MapValidationPlacementIssue placementIssue = default)
{
    public NetEntity Entity = entity;
    public string Name = name;
    public string Grid = grid;
    public int X = x;
    public int Y = y;
    public int AirAlarms = airAlarms;
    public int FireAlarms = fireAlarms;
    public int RequiredFireAlarms = requiredFireAlarms;
    public bool Firelock = firelock;
    public MapValidationIssueKind Kind = kind;
    public bool GlassDoor = glassDoor;
    public bool MissingFirelock = missingFirelock;
    public bool WrongFirelock = wrongFirelock;
    public List<MapValidationAlarmLink> LinkedAlarms = linkedAlarms ?? [];
    public string Detail = detail;
    public string Expected = expected;
    public bool WrongTile = wrongTile;
    public bool MissingGrille = missingGrille;
    public MapValidationPowerIssue PowerIssue = powerIssue;
    public MapValidationNameIssue NameIssue = nameIssue;
    public bool UnlinkedAlarm = unlinkedAlarm;
    public NetEntity? GridEntity = gridEntity;
    public MapValidationPipeIssue PipeIssue = pipeIssue;
    public MapValidationAlarmIssue AlarmIssue = alarmIssue;
    public PipeDirection MissingPipeDirections = missingPipeDirections;
    public MapValidationDockingIssue DockingIssue = dockingIssue;
    public MapValidationPlacementIssue PlacementIssue = placementIssue;
}

[Serializable, NetSerializable]
public sealed class MapValidationAlarmLink(
    NetEntity entity, string name, string? grid, Vector2i? tile, bool air, bool fire)
{
    public NetEntity Entity = entity;
    public string Name = name;
    public string? Grid = grid;
    public Vector2i? Tile = tile;
    public bool Air = air;
    public bool Fire = fire;
}

[Serializable, NetSerializable]
public sealed class MapValidationTeleportEvent(NetEntity entity) : EntityEventArgs
{
    public NetEntity Entity = entity;
}

[Serializable, NetSerializable]
public sealed class MapValidationTileFixEvent(
    NetEntity entity, NetEntity grid, Vector2i tile, MapValidationIssueKind kind, string actualTile, string doorTile) : EntityEventArgs
{
    public NetEntity Entity = entity;
    public NetEntity Grid = grid;
    public Vector2i Tile = tile;
    public MapValidationIssueKind Kind = kind;
    public string ActualTile = actualTile;
    public string DoorTile = doorTile;
}

[Serializable, NetSerializable]
public sealed class MapValidationTileFixResultEvent(MapValidationStatus status) : EntityEventArgs
{
    public MapValidationStatus Status = status;
}

[Serializable, NetSerializable]
public sealed class RequestDisposalGridsEvent : EntityEventArgs;

[Serializable, NetSerializable]
public sealed class DisposalGridsEvent(MapValidationStatus status, List<DisposalGrid> grids, NetEntity? currentGrid) : EntityEventArgs
{
    public MapValidationStatus Status = status;
    public List<DisposalGrid> Grids = grids;
    public NetEntity? CurrentGrid = currentGrid;
}

[Serializable, NetSerializable]
public sealed class DisposalGrid(NetEntity entity, string name)
{
    public NetEntity Entity = entity;
    public string Name = name;
}

[Serializable, NetSerializable]
public sealed class RequestDisposalValidationEvent(NetEntity grid, bool ignoreToilets) : EntityEventArgs
{
    public NetEntity Grid = grid;
    public bool IgnoreToilets = ignoreToilets;
}

[Serializable, NetSerializable]
public sealed class DisposalValidationResultEvent(MapValidationStatus status, NetEntity grid, List<DisposalValidationLine> lines) : EntityEventArgs
{
    public MapValidationStatus Status = status;
    public NetEntity Grid = grid;
    public List<DisposalValidationLine> Lines = lines;
}

[Serializable, NetSerializable]
public sealed class DisposalValidationLine(string text, bool isError, List<Vector2i> tiles)
{
    public string Text = text;
    public bool IsError = isError;
    public List<Vector2i> Tiles = tiles;
}

[Serializable, NetSerializable]
public sealed class DisposalValidationTeleportEvent(NetEntity grid, Vector2i tile) : EntityEventArgs
{
    public NetEntity Grid = grid;
    public Vector2i Tile = tile;
}
// oheligs-mapping-tricks-end
