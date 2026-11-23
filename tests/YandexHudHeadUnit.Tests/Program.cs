using System.Buffers.Binary;
using System.Text;
using WiiYiiHudNavigator.Common.Models;
using YandexHudHeadUnit;
using YandexNotificationBridge;

int checks = 0;
void Check(bool condition, string label) { checks++; if (!condition) throw new Exception(label); }
Check(NavigationSource.AcceptsPackage("ru.yandex.yandexnavi"), "Head unit reads the standalone Navigator");
Check(!NavigationSource.AcceptsPackage("ru.yandex.yandexmaps"), "Maps cannot override the Navigator route");
Check(!NavigationSource.AcceptsPackage(null) && !NavigationSource.AcceptsPackage("ru.yandex.yandexnavi.fake"), "Exact source whitelist");
byte[] Decode(byte[] frame)
{
    string encoded = Encoding.ASCII.GetString(frame);
    Check(encoded[0] == '^' && encoded[^1] == '$', "Frame delimiters");
    var bytes = Convert.FromBase64String(encoded[1..^1]);
    Check(bytes[0] == 0x31 && bytes[1] == 0x30 && bytes[4] == 7, "Frame header");
    Check((bytes[2] << 8 | bytes[3]) == bytes.Where((_, i) => i != 2 && i != 3).Sum(b => (int)b), "Checksum independently verified");
    return bytes;
}
var clear = HudProtocol.Frames(HudProtocol.Clear());
string[] clearGolden = ["3130006A0701000000000100000000", "31300071070900000000", "3130009C0706012D", "3130006B0703000000", "3130012007040F0F0F0F0F0F0F0F0F0F0F0F"];
for (int i = 0; i < clear.Length; i++) Check(Convert.ToHexString(Decode(clear[i])) == clearGolden[i], "Exact cleared frame " + i);

long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
var source = new BridgeState(true, "UTurnLeft", 1000, "Разворот — улица Ёлочная", 12500, 3690, now, 1, now,
    CameraDistanceMeters: 1000, CameraObservedAtUnixMilliseconds: now, Lanes: "L!,S,R", LanesObservedAtUnixMilliseconds: now);
var data = HudProtocol.Map(source, true);
var frames = HudProtocol.Frames(data);
Check(Convert.ToHexString(Decode(frames[0])) == "313001650701000803E80100000008", "Left U-turn frame, 1000 m");
Check(Convert.ToHexString(Decode(frames[3])) == "3130015707030103E8", "Camera 1000 m, separate command");
Check(Decode(frames[1])[6..].SequenceEqual(new byte[] { 1, 2, 0, 125 }), "ETA rounds half minute away from zero");
Check(Decode(frames[4])[6..].SequenceEqual(new byte[] { 0x81, 0, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15 }), "Lane positions + recommendation + padding");
var road = Decode(frames[2]);
Check(road[6] == road.Length - 7, "Street byte length");
Check(Encoding.ASCII.GetString(road[7..]) == "Razvorot - ulitsa Yolochnaya", "No CJK street corruption");

foreach (var (name, code) in new (string, byte)[] { ("Left", 2), ("Right", 3), ("LeftWide", 4), ("RightWide", 5), ("LeftFork", 4), ("RightFork", 5), ("LeftSharp", 6), ("RightSharp", 7), ("UTurnLeft", 8), ("UTurnRight", 19), ("Straight", 9), ("Finish", 15) })
{
    var raw = Decode(HudProtocol.Frames(HudProtocol.Map(source with { Maneuver = name }, true))[0]);
    Check(raw[6] == 0 && raw[7] == code && raw[13] == 0 && raw[14] == code, "Native maneuver " + name);
}
var largeDistance = Decode(HudProtocol.Frames(HudProtocol.Map(source with { NextTurnDistanceMeters = 70000 }, true))[0]);
Check(largeDistance[8..13].SequenceEqual(new byte[] { 0x11, 0x70, 1, 0, 1 }), "Distance above 65535 preserved");
var noTurn = HudProtocol.Map(source with { Maneuver = "unrecognized" }, true);
Check(Decode(HudProtocol.Frames(noTurn)[0])[6..10].All(b => b == 0), "Unknown turn does not draw P or stale distance");
Check(noTurn.CameraDistance == 1000 && noTurn.NextTurnRoadName != "-", "Unknown turn preserves warning and street");
var stale = HudProtocol.Map(source with { ObservedAtUnixMilliseconds = now - 6000 }, true);
Check(HudProtocol.Frames(stale).Select(Convert.ToHexString).SequenceEqual(clear.Select(Convert.ToHexString)), "Stale whole snapshot clears every field");
var noRoute = HudProtocol.Map(source with { Active = false, Mode = "idle" }, true);
Check(HudProtocol.Frames(noRoute).Select(Convert.ToHexString).SequenceEqual(clear.Select(Convert.ToHexString)), "Route end clears every field");
Check(HudProtocol.Map(source with { CameraObservedAtUnixMilliseconds = now - 11000 }, true).CameraDistance == 0, "Expired camera");
Check(HudProtocol.Map(source with { CameraDistanceMeters = -5 }, true).CameraDistance == 0, "Already passed camera");
Check(HudProtocol.Map(source with { LanesObservedAtUnixMilliseconds = now - 31000 }, true).LaneGuidance!.Lanes[0].Direction == LaneDirection.Cancel, "Expired lane row");
Check(HudProtocol.Map(source with { LanesObservedAtUnixMilliseconds = now - 6000 }, true).LaneGuidance!.Lanes[0].Direction != LaneDirection.Cancel, "Lane row held while the Navigator still shows it");
Check(HudProtocol.Map(source, false).LaneGuidance!.Lanes[0].Direction == LaneDirection.Cancel, "Disabled lane row");
var free = HudProtocol.Map(source with { Active = false, Mode = "free", CurrentRoad = "Ленина", SpeedLimitKph = 60 }, true);
Check(free.CameraDistance == 1000 && free.NextTurnRoadName == "60 km/h | Lenina" && free.NextTurnDistance == 0, "Free drive without stale maneuver");
var sent = new List<byte>();
using var stop = new CancellationTokenSource();
bool cancelled = false;
try
{
    await HudPacketWriter.SendAsync(frames, chunk =>
    {
        Check(chunk.Length <= 20, "MTU 23 uses at most 20 payload bytes");
        sent.AddRange(chunk);
        stop.Cancel(); // Stop arrives in the middle of the first navigation frame.
        return Task.CompletedTask;
    }, stop.Token, () => Task.CompletedTask);
}
catch (OperationCanceledException) { cancelled = true; }
Check(cancelled && sent.SequenceEqual(frames[0]), "Stop finishes the current frame but sends no stale next frame");
sent.Clear();
await HudPacketWriter.SendAsync(clear, chunk => { sent.AddRange(chunk); return Task.CompletedTask; }, CancellationToken.None, () => Task.CompletedTask);
Check(sent.SequenceEqual(clear.SelectMany(f => f)), "Clear writes all complete frames in order");
int writes = 0;
bool disconnected = false;
try
{
    await HudPacketWriter.SendAsync(frames, _ => { writes++; throw new IOException("Disconnected"); }, CancellationToken.None, () => Task.CompletedTask);
}
catch (IOException) { disconnected = true; }
Check(disconnected && writes == 1, "Native failure aborts remaining chunks");
Check(ReconnectPolicy.ShouldResume(true, true, Activation.Navigator, "00:11:22:33:44:55", false, true), "saved enabled HUD resumes on navigator activation");
Check(!ReconnectPolicy.ShouldResume(true, false, Activation.Navigator, "00:11:22:33:44:55", false, true), "explicit Stop blocks navigator reconnection");
Check(!ReconnectPolicy.ShouldResume(true, false, Activation.Notification, "00:11:22:33:44:55", false, true), "explicit Stop blocks notification reconnection");
Check(ReconnectPolicy.ShouldResume(true, false, Activation.App, "00:11:22:33:44:55", false, true), "opening the app re-arms a stopped transfer");
Check(ReconnectPolicy.ShouldResume(true, false, Activation.Boot, "00:11:22:33:44:55", false, true), "boot re-arms a stopped transfer");
Check(ReconnectPolicy.ShouldResume(true, false, Activation.Automation, "00:11:22:33:44:55", false, true), "automation connect always arms the transfer");
Check(!ReconnectPolicy.ShouldResume(false, true, Activation.App, "00:11:22:33:44:55", false, true), "automatic connection toggle is honored");
Check(!ReconnectPolicy.ShouldResume(true, true, Activation.Navigator, "", false, true), "first install never connects to an arbitrary HUD");
Check(!ReconnectPolicy.ShouldResume(true, true, Activation.Navigator, "00:11:22:33:44:55", true, true), "recovery does not create parallel workers");
Check(!ReconnectPolicy.ShouldResume(true, true, Activation.Navigator, "00:11:22:33:44:55", false, false), "recovery waits for Bluetooth permission");
const string package = "com.avashield.yandexhud.phone";
Check(HudAutomation.Parse(package, package + ".CONNECT") == HudCommand.Connect, "automation CONNECT action parsed");
Check(HudAutomation.Parse(package, package + ".DISCONNECT") == HudCommand.Disconnect, "automation DISCONNECT action parsed");
Check(HudAutomation.Parse(package, package + ".EXIT") == HudCommand.Exit, "automation EXIT action parsed");
Check(HudAutomation.Parse(package, package + ".OPEN") == HudCommand.Open, "automation OPEN action parsed");
Check(HudAutomation.Parse(package, "com.avashield.yandexhud.headunit.CONNECT") == HudCommand.None, "the other flavor action is ignored");
Check(HudAutomation.Parse(package, null) == HudCommand.None && HudAutomation.Parse(null, package + ".CONNECT") == HudCommand.None, "empty automation intents are ignored");
Check(HudAutomation.Action(package, HudCommand.Exit) == package + ".EXIT", "automation EXIT action built");
Check(ReconnectPolicy.WokeFromSleep(1000, 61000), "stale connected GATT is renewed after head unit sleep");
Check(!ReconnectPolicy.WokeFromSleep(0, 61000) && !ReconnectPolicy.WokeFromSleep(1000, 1800), "normal cycles and initial startup keep connection");
Check(ReconnectPolicy.RetrySeconds(1) == 5 && ReconnectPolicy.RetrySeconds(100) == 30, "offline HUD retries remain bounded");
using var signal = new ReconnectSignal();
signal.Pulse(); signal.Pulse();
Check(await signal.WaitAsync(0, CancellationToken.None), "wakeup before wait is not lost");
Check(!await signal.WaitAsync(0, CancellationToken.None), "duplicate wakeups do not cause reconnect storms");
var pendingWake = signal.WaitAsync(30000, CancellationToken.None);
signal.Pulse();
Check(await pendingWake.WaitAsync(TimeSpan.FromSeconds(1)), "button or adapter change interrupts long backoff immediately");
using var cancelWait = new CancellationTokenSource();
var pendingStop = signal.WaitAsync(30000, cancelWait.Token);
cancelWait.Cancel();
bool waitStopped = false;
try { await pendingStop; } catch (OperationCanceledException) { waitStopped = true; }
Check(waitStopped, "Stop interrupts offline backoff");
foreach (var (elapsed, code) in new (long, byte)[] { (0, 2), (3000, 3), (6000, 8), (9000, 19) })
{
    var sample = HudArrowCheck.At(elapsed)!;
    Check(sample.NextTurnRoadName!.StartsWith("TEST ") && sample.CameraDistance == 0 && sample.EtaDistanceRemaining == 0,
        "stationary test is labeled and contains no real route warnings");
    Check(Decode(HudProtocol.Frames(sample)[0])[7] == code, "stationary arrow check reaches native command " + code);
}
Check(HudArrowCheck.At(-1) is null && HudArrowCheck.At(12000) is null, "stationary test is bounded and returns to current navigation");

long locationNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
var location = new HudLocation(55.75, 37.62, 12.5, 180, 5, locationNow);
Check(location.IsUsable(locationNow), "fresh GPS location is usable");
Check(!location.IsUsable(locationNow + HudLocation.MaxAgeMilliseconds + 1), "stale GPS location is rejected");
Check(!(location with { Latitude = 91 }).IsUsable(locationNow), "latitude outside range is rejected");
Check(!(location with { Longitude = -181 }).IsUsable(locationNow), "longitude outside range is rejected");
Check(!(location with { Latitude = double.NaN }).IsUsable(locationNow), "nonfinite coordinate is rejected");
Check(!(location with { AccuracyMeters = HudLocation.MaxAccuracyMeters + 1 }).IsUsable(locationNow), "low accuracy is rejected");
Check(!(location with { AccuracyMeters = double.NaN }).IsUsable(locationNow), "nonfinite accuracy is rejected");
Check(!(location with { TimestampUnixMilliseconds = locationNow + 10000 }).IsUsable(locationNow), "future location is rejected");
Check(!(location with { TimestampUnixMilliseconds = 0 }).IsUsable(locationNow), "missing timestamp is rejected");
Check(!(location with { BearingDegrees = 361 }).IsUsable(locationNow), "bearing outside range is rejected");
Check(!(location with { SpeedMetersPerSecond = -1 }).IsUsable(locationNow), "negative speed is rejected");
Check(StartupPolicy.ShouldAutoStart(true, false, false), "autostart opens Navigator when the app is opened");
Check(!StartupPolicy.ShouldAutoStart(false, false, false), "disabled autostart does nothing");
Check(!StartupPolicy.ShouldAutoStart(true, true, false), "returning from Navigator does not reopen it");
Check(!StartupPolicy.ShouldAutoStart(true, false, true), "autostart is suppressed for debug probes");
// ---- ESP32 HUD protocol v1 encoder (golden vectors) ----
long espTs = 1762500000000;
string Hex(byte[] bytes) => Convert.ToHexString(bytes);
void Vector(string label, byte[] actual, string expected) =>
    Check(Hex(actual) == expected.ToUpperInvariant(),
        Hex(actual) == expected.ToUpperInvariant()
            ? label
            : $"{label}: actual {Hex(actual)} expected {expected.ToUpperInvariant()}");
byte[]? Group(byte[] message, byte group)
{
    int i = 8;
    int end = message.Length - 2;
    while (i + 2 <= end)
    {
        int length = message[i + 1];
        if (i + 2 + length > end) return null;
        if (message[i] == group) return message[(i + 2)..(i + 2 + length)];
        i += 2 + length;
    }
    return null;
}
bool HasGroup(byte[] message, byte group) => Group(message, group) is not null;
BridgeState State(bool active, string? maneuver = null, double distance = 0, string? road = null,
    double remaining = 0, double seconds = 0, string mode = "route", string? currentRoad = null,
    int limit = 0, double camera = 0, long cameraAt = 0, string? lanes = null,
    string source = "notification", bool screen = false, string? roadEvent = null,
    double eventDistance = 0, long observed = 0, int roundaboutExit = 0) =>
    new(active, maneuver, distance, road, remaining, seconds, espTs, 1, observed,
        Mode: mode, CameraDistanceMeters: camera, CameraObservedAtUnixMilliseconds: cameraAt,
        Source: source, CurrentRoad: currentRoad, SpeedLimitKph: limit, RoadEvent: roadEvent,
        RoadEventDistanceMeters: eventDistance, ScreenReaderConnected: screen, Lanes: lanes,
        LanesObservedAtUnixMilliseconds: lanes is null ? 0 : observed, RoundaboutExit: roundaboutExit);

var espIdle = State(false, mode: "idle", observed: espTs);
var espRoute = State(true, "Right", 300, "Тверская", 12500, 3690, "route", "Ленина", 60,
    lanes: "R!,S,L", source: "screen", screen: true, observed: espTs);
var espCamera = State(true, null, 0, null, 12500, 3690, "route", null, 60,
    camera: 1000, cameraAt: espTs, roadEvent: "ДТП", eventDistance: 800, observed: espTs);
var espFree = State(false, null, 0, null, 0, 0, "free", "Ленина", 60, observed: espTs);
var espFar = State(true, "Right", 70000, "М-7", 0, 0, "route", null, 90, observed: espTs);
var espRerouting = State(true, "Rerouting", 0, null, 12500, 3690, "route", null, 0, observed: espTs);
var espFreeCamera = State(false, null, 0, null, 0, 0, "free", "Ленина", 60,
    camera: 1000, cameraAt: espTs, observed: espTs);
var espRoundabout = State(true, "Roundabout", 350, null, 4000, 240, "route", null, 0, observed: espTs);
var espRoundaboutExit = State(true, "Roundabout", 350, null, 4000, 240, "route", null, 0,
    observed: espTs, roundaboutExit: 2);

Vector("ESP32 idle", Esp32HudProtocol.EncodeState(espIdle, true, espTs, 100), Esp32HudVectors.Idle);
Vector("ESP32 route right 300 m", Esp32HudProtocol.EncodeState(espRoute, true, espTs, 101), Esp32HudVectors.RouteRight300M);
Vector("ESP32 camera 1000 m", Esp32HudProtocol.EncodeState(espCamera, true, espTs, 102), Esp32HudVectors.Camera1000M);
Vector("ESP32 free", Esp32HudProtocol.EncodeState(espFree, true, espTs, 103), Esp32HudVectors.Free);
Vector("ESP32 far maneuver", Esp32HudProtocol.EncodeState(espFar, true, espTs, 104, includeMeta: false), Esp32HudVectors.FarManeuver70000M);
Vector("ESP32 rerouting", Esp32HudProtocol.EncodeState(espRerouting, true, espTs, 105, includeMeta: false), Esp32HudVectors.Rerouting);
Vector("ESP32 position", Esp32HudProtocol.EncodePosition(new HudLocation(55.7558, 37.6173, 12.5, 45, 3.5, espTs), 900), Esp32HudVectors.Position);
Vector("ESP32 free camera", Esp32HudProtocol.EncodeState(espFreeCamera, true, espTs, 106), Esp32HudVectors.FreeCamera);
Vector("ESP32 roundabout", Esp32HudProtocol.EncodeState(espRoundabout, true, espTs, 107), Esp32HudVectors.Roundabout);
Vector("ESP32 roundabout exit", Esp32HudProtocol.EncodeState(espRoundaboutExit, true, espTs, 108), Esp32HudVectors.RoundaboutExit);
Vector("ESP32 position NaN", Esp32HudProtocol.EncodePosition(new HudLocation(55.7558, 37.6173, null, null, 3.5, espTs), 901), Esp32HudVectors.PositionNan);

Check(!HasGroup(Esp32HudProtocol.EncodeState(espRoundabout, true, espTs, 110),
    Esp32HudProtocolConstants.GroupG11_ROUNDABOUT_EXIT), "ESP32 roundabout: no G11 without exit number");
Check(!HasGroup(Esp32HudProtocol.EncodeState(State(true, "Right", 300, null, 0, 0, observed: espTs,
    roundaboutExit: 2), true, espTs, 111), Esp32HudProtocolConstants.GroupG11_ROUNDABOUT_EXIT),
    "ESP32 roundabout exit: G11 only with roundabout");
Check(!HasGroup(Esp32HudProtocol.EncodeState(State(true, "Roundabout", 350, null, 0, 0, observed: espTs,
    roundaboutExit: 100), true, espTs, 112), Esp32HudProtocolConstants.GroupG11_ROUNDABOUT_EXIT),
    "ESP32 roundabout exit: out-of-range G11 omitted");

// Coordinate round-trip: negative latitude/longitude, zero speed, NaN bearing.
var espPosition2 = new HudLocation(-33.8688, 151.2093, 0.0, null, 1.5, espTs);
var espPositionBytes = Esp32HudProtocol.EncodePosition(espPosition2, 1234);
Check(espPositionBytes.Length == 48, "ESP32 position: length");
Check(espPositionBytes[0] == Esp32HudProtocolConstants.Version &&
      espPositionBytes[1] == Esp32HudProtocolConstants.TypePosition, "ESP32 position: header");
var espPositionG9 = Group(espPositionBytes, Esp32HudProtocolConstants.GroupG9_POSITION);
Check(espPositionG9 is { Length: 36 }, "ESP32 position: G9 length");
var espG9 = espPositionG9!;
Check(BinaryPrimitives.ReadDoubleLittleEndian(espG9.AsSpan(0)) == -33.8688, "ESP32 position: negative latitude");
Check(BinaryPrimitives.ReadDoubleLittleEndian(espG9.AsSpan(8)) == 151.2093, "ESP32 position: longitude");
Check(BinaryPrimitives.ReadSingleLittleEndian(espG9.AsSpan(16)) == 0.0f, "ESP32 position: zero speed");
Check(BinaryPrimitives.ReadInt32LittleEndian(espG9.AsSpan(20)) == unchecked((int)0x7FC00000),
    "ESP32 position: canonical NaN bearing");
Check(BinaryPrimitives.ReadSingleLittleEndian(espG9.AsSpan(24)) == 1.5f, "ESP32 position: accuracy");
Check(BinaryPrimitives.ReadInt64LittleEndian(espG9.AsSpan(28)) == espTs, "ESP32 position: timestamp");
Check(Esp32HudProtocol.Crc16(espPositionBytes.AsSpan(0, espPositionBytes.Length - 2)) ==
      BinaryPrimitives.ReadUInt16LittleEndian(espPositionBytes.AsSpan(espPositionBytes.Length - 2)),
    "ESP32 position: CRC");
var espPositionChunks = Esp32HudProtocol.Fragment(espPositionBytes, 23);
Check(espPositionChunks.Count == 3, "ESP32 position: MTU 23 uses 3 chunks");
Check(espPositionChunks.All(c => c[0] == Esp32HudProtocolConstants.FragmentMagic), "ESP32 position: fragment magic");
Check(espPositionChunks.SelectMany(c => c.Skip(3)).SequenceEqual(espPositionBytes), "ESP32 position: fragments reassemble");
Check(Esp32HudProtocol.Fragment(espPositionBytes, 247).Count == 1, "ESP32 position: MTU 247 uses one write");

var espRouteMessage = Esp32HudProtocol.EncodeState(espRoute, true, espTs, 101);
var espChunks = Esp32HudProtocol.Fragment(espRouteMessage, 23);
Check(espChunks.Count == 5, "ESP32 MTU 23 route message uses 5 chunks");
Check(espChunks.All(c => c[0] == Esp32HudProtocolConstants.FragmentMagic), "ESP32 fragment magic");
Check(espChunks.SelectMany(c => c.Skip(3)).SequenceEqual(espRouteMessage), "ESP32 fragments reassemble");
Check(Esp32HudProtocol.Fragment(espRouteMessage, 247).Count == 1, "ESP32 MTU 247 uses one write");
Check(Esp32HudProtocol.Crc16(Encoding.ASCII.GetBytes("123456789")) == 0x29B1, "ESP32 CRC check vector");

// ---- ESP32 G12 lanes_v2 (format rule 13) and the 197-byte budget (rule 14) ----
var espLanesCompound = State(true, "Right", 300, observed: espTs, lanes: "S+R!,S");
Vector("ESP32 lanes v2 compound", Esp32HudProtocol.EncodeState(espLanesCompound, true, espTs, 110),
    Esp32HudVectors.LanesV2Compound);

var espLanesSpecialBus = State(true, "Straight", 150, source: "screen", screen: true,
    observed: espTs, lanes: "L!,S:bus,S:bus");
Vector("ESP32 lanes v2 special bus", Esp32HudProtocol.EncodeState(espLanesSpecialBus, true, espTs, 111),
    Esp32HudVectors.LanesV2SpecialBus);

var espLanesKind5 = State(true, observed: espTs);
Vector("ESP32 lanes v2 kind 5", Esp32HudProtocol.EncodeSnapshot(espLanesKind5, espTs, 112,
    [new LaneCell(0x0001, 5, false)]), Esp32HudVectors.LanesV2Kind5);

// ---- G15 lanes next and G16 ETA (additive groups 0x10 and 0x11) ----
var espLanesNextState = State(true, "Right", 300, observed: espTs);
LaneCell[] espMainLanes = [new(0x0041, 0, true), new(0x0001, 0, false)];
LaneCell[] espNextLanes = [new(0x0004, 0, true), new(0x0001, 0, false)];
var espLanesNext = Esp32HudProtocol.EncodeSnapshot(espLanesNextState, espTs, 114, espMainLanes,
    nextLanes: espNextLanes, etaMinutes: 545);
Vector("ESP32 lanes next v2", espLanesNext, Esp32HudVectors.LanesNextV2);

var espNextGroup = Group(espLanesNext, Esp32HudProtocolConstants.GroupG15_LANES_NEXT);
Check(espNextGroup is { Length: 7 } && espNextGroup[0] == 2 &&
      BinaryPrimitives.ReadUInt16LittleEndian(espNextGroup.AsSpan(1)) == 0x0004 &&
      espNextGroup[3] == 0x80 &&
      BinaryPrimitives.ReadUInt16LittleEndian(espNextGroup.AsSpan(4)) == 0x0001,
    "ESP32 G15: next lane set uses the G12 layout");
var espEtaGroup = Group(espLanesNext, Esp32HudProtocolConstants.GroupG16_ETA_LOCAL);
Check(espEtaGroup is { Length: 2 } && BinaryPrimitives.ReadUInt16LittleEndian(espEtaGroup) == 545,
    "ESP32 G16: 09:05 is 545 minutes from local midnight");

// ---- G17 lane emphasis (additive group 0x12) ----
LaneCell[] espEmphasisLanes = [new(0x0021, 0, true, 0x0020), new(0x0001, 0, false)];
var espEmphasis = Esp32HudProtocol.EncodeSnapshot(espLanesNextState, espTs, 115, espEmphasisLanes);
var espEmphasisGroup = Group(espEmphasis, Esp32HudProtocolConstants.GroupG17_LANES_EMPHASIS);
Check(espEmphasisGroup is { Length: 5 } && espEmphasisGroup[0] == 2 &&
      BinaryPrimitives.ReadUInt16LittleEndian(espEmphasisGroup.AsSpan(1)) == 0x0020 &&
      BinaryPrimitives.ReadUInt16LittleEndian(espEmphasisGroup.AsSpan(3)) == 0x0000,
    "ESP32 G17: dim masks follow the G12 cell order");

var espPlainLanes = Esp32HudProtocol.EncodeSnapshot(espLanesNextState, espTs, 116, espMainLanes);
Check(!HasGroup(espPlainLanes, Esp32HudProtocolConstants.GroupG17_LANES_EMPHASIS),
    "ESP32 G17: a fully highlighted set omits the group");

var espBadEmphasis = Esp32HudProtocol.EncodeSnapshot(espLanesNextState, espTs, 117,
    [new LaneCell(0x0001, 0, true, 0x0040)]);
Check(!HasGroup(espBadEmphasis, Esp32HudProtocolConstants.GroupG17_LANES_EMPHASIS),
    "ESP32 G17: a dim direction outside the mask is never encoded");

var espSameNext = Esp32HudProtocol.EncodeSnapshot(espLanesNextState, espTs, 118, espMainLanes,
    nextLanes: espMainLanes, etaMinutes: 545);
Check(!HasGroup(espSameNext, Esp32HudProtocolConstants.GroupG15_LANES_NEXT),
    "ESP32 G15: a next set equal to the main set is not sent");
Check(HasGroup(espSameNext, Esp32HudProtocolConstants.GroupG12_LANES_V2),
    "ESP32 G15: the main set still goes out when the next set is skipped");

var espNoEta = Esp32HudProtocol.EncodeSnapshot(espLanesNextState, espTs, 116, espMainLanes,
    etaMinutes: 1440);
Check(!HasGroup(espNoEta, Esp32HudProtocolConstants.GroupG16_ETA_LOCAL),
    "ESP32 G16: 1440 is out of range and never wraps to midnight");
Check(HasGroup(espNoEta, Esp32HudProtocolConstants.GroupG12_LANES_V2),
    "ESP32 G16: the rest of the snapshot is unaffected");

var espIdleEta = Esp32HudProtocol.EncodeSnapshot(
    State(false, observed: espTs) with { Mode = "idle", Active = false }, espTs, 117,
    null, etaMinutes: 545);
Check(!HasGroup(espIdleEta, Esp32HudProtocolConstants.GroupG16_ETA_LOCAL),
    "ESP32 G16: idle snapshot carries no ETA group");

var espEightLaneMessage = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "S,L,R,S,L,R,S,U"), true, espTs, 120);
var espEightG2 = Group(espEightLaneMessage, Esp32HudProtocolConstants.GroupG2_LANES);
Check(espEightG2 is { Length: 9 } && espEightG2[0] == 8, "ESP32 lanes: G2 carries eight simple cells");
Check(!HasGroup(espEightLaneMessage, Esp32HudProtocolConstants.GroupG12_LANES_V2),
    "ESP32 lanes: simple cells never add G12");

var espCompoundMessage = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "S+R!,L"), true, espTs, 121);
var espCompoundG12 = Group(espCompoundMessage, Esp32HudProtocolConstants.GroupG12_LANES_V2);
Check(espCompoundG12 is { Length: 7 } && espCompoundG12[0] == 2, "ESP32 lanes: compound cell goes to G12");
Check(espCompoundG12 is not null &&
      BinaryPrimitives.ReadUInt16LittleEndian(espCompoundG12.AsSpan(1)) == 0x0041 &&
      espCompoundG12[3] == 0x80,
    "ESP32 lanes: compound mask and recommendation");
Check(espCompoundG12 is not null &&
      BinaryPrimitives.ReadUInt16LittleEndian(espCompoundG12.AsSpan(4)) == 0x0004 &&
      espCompoundG12[6] == 0,
    "ESP32 lanes: second G12 cell");
Check(!HasGroup(espCompoundMessage, Esp32HudProtocolConstants.GroupG2_LANES), "ESP32 lanes: G12 excludes G2");

var espUnknownMessage = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "?,L"), true, espTs, 122);
var espUnknownG12 = Group(espUnknownMessage, Esp32HudProtocolConstants.GroupG12_LANES_V2);
Check(espUnknownG12 is { Length: 7 } && espUnknownG12[0] == 2 &&
      BinaryPrimitives.ReadUInt16LittleEndian(espUnknownG12.AsSpan(1)) == 0 &&
      espUnknownG12[3] == 0 &&
      BinaryPrimitives.ReadUInt16LittleEndian(espUnknownG12.AsSpan(4)) == 0x0004,
    "ESP32 lanes: unknown sign is mask 0 in G12");
Check(!HasGroup(espUnknownMessage, Esp32HudProtocolConstants.GroupG2_LANES), "ESP32 lanes: unknown sign excludes G2");

// The lane row expires by its own stamp, not by the snapshot's: a row carried
// into a newer snapshot keeps the stamp of the broadcast that produced it, so
// the five-second window cannot be extended by repeating the snapshot.
var espLaneStampOld = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "R!,S,L") with
    {
        ObservedAtUnixMilliseconds = espTs,
        LanesObservedAtUnixMilliseconds = espTs - Esp32HudProtocol.ManeuverFreshMs - 1000
    },
    true, espTs, 131);
Check(!HasGroup(espLaneStampOld, Esp32HudProtocolConstants.GroupG2_LANES) &&
      !HasGroup(espLaneStampOld, Esp32HudProtocolConstants.GroupG12_LANES_V2),
    "ESP32 lanes: a carried row older than the freshness window is not sent");
Check(HasGroup(espLaneStampOld, Esp32HudProtocolConstants.GroupG1_MANEUVER),
    "ESP32 lanes: the rest of the snapshot survives a stale lane row");

var espLaneStampEdgeInside = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "S+R!,L") with
    {
        LanesObservedAtUnixMilliseconds = espTs - Esp32HudProtocol.ManeuverFreshMs + 1000
    },
    true, espTs, 132);
Check(HasGroup(espLaneStampEdgeInside, Esp32HudProtocolConstants.GroupG12_LANES_V2),
    "ESP32 lanes: a row inside the window is still sent");

var espLaneStampEdgeOutside = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "S+R!,L") with
    {
        LanesObservedAtUnixMilliseconds = espTs - Esp32HudProtocol.ManeuverFreshMs - 1000
    },
    true, espTs, 133);
Check(!HasGroup(espLaneStampEdgeOutside, Esp32HudProtocolConstants.GroupG12_LANES_V2),
    "ESP32 lanes: a row past the window is dropped on its own stamp");

var espLaneFuture = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "R!,S,L") with
    {
        LanesObservedAtUnixMilliseconds = espTs + 8000
    },
    true, espTs, 134);
Check(!HasGroup(espLaneFuture, Esp32HudProtocolConstants.GroupG12_LANES_V2),
    "ESP32 lanes: a stamp from the future is not trusted");

var espBit12Message = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "RFL,S+SHL!"), true, espTs, 123);
var espBit12G12 = Group(espBit12Message, Esp32HudProtocolConstants.GroupG12_LANES_V2);
Check(espBit12G12 is { Length: 7 } && espBit12G12[0] == 2 &&
      BinaryPrimitives.ReadUInt16LittleEndian(espBit12G12.AsSpan(1)) == 0x1000 &&
      BinaryPrimitives.ReadUInt16LittleEndian(espBit12G12.AsSpan(4)) == 0x0201,
    "ESP32 lanes: bit 12 and two-bit masks reach G12");

var espStaleLaneMessage = Esp32HudProtocol.EncodeState(
    State(true, "Right", 300, observed: espTs, lanes: "S+R") with
    {
        LanesObservedAtUnixMilliseconds = espTs - 7000
    }, true, espTs, 124);
Check(!HasGroup(espStaleLaneMessage, Esp32HudProtocolConstants.GroupG2_LANES) &&
      !HasGroup(espStaleLaneMessage, Esp32HudProtocolConstants.GroupG12_LANES_V2),
    "ESP32 lanes: cells older than the 6 s freshness window are not sent");

var espMaxState = State(true, "Roundabout", 250, "Проспект Шестидесятилетия Октября", 12500, 3690,
    "route", "Площадь Краснопресненская Застава", 60, camera: 1000, cameraAt: espTs,
    roadEvent: "ДТП", eventDistance: 800, observed: espTs, roundaboutExit: 2);
LaneCell[] espMaxLanes =
[
    new(0x0041, 0, true), new(0x0001, Esp32HudProtocolConstants.LANE_KIND_BUS, false),
    new(0x0001, 0, false), new(0x0001, 0, false), new(0x0001, 0, false), new(0x0001, 0, false),
    new(0x0001, 0, false), new(0x0001, 0, false)
];
var espMaxMessage = Esp32HudProtocol.EncodeSnapshot(espMaxState, espTs, 113, espMaxLanes,
    nextLanes: espMaxLanes, etaMinutes: 545);
Vector("ESP32 lanes v2 max snapshot", espMaxMessage, Esp32HudVectors.MaxSnapshot);
Check(espMaxMessage.Length == 196, "ESP32 max snapshot is 196 bytes");
Check(espMaxMessage.Length <= Esp32HudProtocol.MaxSnapshotBytes,
    "ESP32 max snapshot stays within the 197-byte budget");
Check(!HasGroup(espMaxMessage, Esp32HudProtocolConstants.GroupG15_LANES_NEXT) &&
      !HasGroup(espMaxMessage, Esp32HudProtocolConstants.GroupG10_META) &&
      !HasGroup(espMaxMessage, Esp32HudProtocolConstants.GroupG7_ROAD_EVENT) &&
      !HasGroup(espMaxMessage, Esp32HudProtocolConstants.GroupG6_CAMERA) &&
      !HasGroup(espMaxMessage, Esp32HudProtocolConstants.GroupG5_SPEED_LIMIT),
    "ESP32 budget drops G15, then G10, then G7, then G6, then G5");
Check(HasGroup(espMaxMessage, Esp32HudProtocolConstants.GroupG12_LANES_V2) &&
      HasGroup(espMaxMessage, Esp32HudProtocolConstants.GroupG11_ROUNDABOUT_EXIT) &&
      HasGroup(espMaxMessage, Esp32HudProtocolConstants.GroupG16_ETA_LOCAL),
    "ESP32 budget keeps G12, G11 and G16");
var espMaxNoLanes = Esp32HudProtocol.EncodeState(espMaxState, false, espTs, 113);
Check(espMaxNoLanes.Length == 189, "ESP32 max snapshot without lanes keeps G10, G7 and G6");
Check(espMaxNoLanes.Length + 2 + 25 == 216, "ESP32 max snapshot input is 216 bytes before the budget");

var espEncoder = new Esp32HudEncoder();
_ = espEncoder.BuildState(espRoute, true, espTs);
var espNoManeuver = espRoute with { Maneuver = "Camera", NextTurnDistanceMeters = 0 };
Check(HasGroup(espEncoder.BuildState(espNoManeuver, true, espTs + 1000), Esp32HudProtocolConstants.GroupG1_MANEUVER),
    "ESP32 holds G1 for 4 s without a fresh maneuver");
Check(!HasGroup(espEncoder.BuildState(espNoManeuver, true, espTs + 6000), Esp32HudProtocolConstants.GroupG1_MANEUVER),
    "ESP32 stops holding G1 after 4 s");

var espLongText = new string('я', 64);
var espTextMessage = Esp32HudProtocol.EncodeState(espRoute with { Road = espLongText }, true, espTs, 1);
var espG3 = Group(espTextMessage, Esp32HudProtocolConstants.GroupG3_NEXT_STREET);
Check(espG3 is { Length: 64 }, "ESP32 text trims to 64 bytes");
Check(espG3 is not null && Encoding.UTF8.GetString(espG3).All(ch => ch == 'я'),
    "ESP32 text trims on a code-point boundary");
var espDirtyMessage = Esp32HudProtocol.EncodeState(espRoute with { Road = "Тест\nРоад" }, true, espTs, 1);
var espDirty = Group(espDirtyMessage, Esp32HudProtocolConstants.GroupG3_NEXT_STREET);
Check(espDirty is not null && Encoding.UTF8.GetString(espDirty) == "ТестРоад",
    "ESP32 removes control characters from text");

// ---- NaviMod receiver payload (modded Navigator broadcast) ----
long naviModNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
Check(NaviModPayload.Parse(null, naviModNow) is null, "NaviMod: empty payload is ignored");
Check(NaviModPayload.Parse("1\u0001RIGHT", naviModNow) is null, "NaviMod: truncated payload is ignored");
Check(NaviModPayload.Parse("1\u0001UNKNOWN\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u00011763111111111", naviModNow) is null,
    "NaviMod: payload without data is not a snapshot");
var naviModPayload = "1\u0001RIGHT\u0001150\u00A0м\u0001\u0001" +
    "!RIGHT90;LEFT90|STRAIGHT_AHEAD;STRAIGHT_AHEAD\u0001;;lane_kind_bus\u0001350 м\u000112 км\u000118 мин\u000118:40\u00010.34\u00018\u0001GREEN\u00011763111111111";
var naviMod = NaviModPayload.Parse(naviModPayload, naviModNow);
Check(naviMod is not null, "NaviMod: full route payload parses");
Check(naviMod!.Maneuver == "Right" && naviMod.NextTurnDistanceMeters == 150, "NaviMod: action and distance map to internal labels");
Check(naviMod.Lanes == "R!,L+S,S:bus", "NaviMod: lanes translate into the intermediate grammar");
Check(naviMod.CameraDistanceMeters == 350 && naviMod.CameraObservedAtUnixMilliseconds == naviModNow, "NaviMod: camera distance parsed with its stamp");
Check(naviMod.RemainingDistanceMeters == 12000 && naviMod.RemainingTimeSeconds == 1080, "NaviMod: eta distance and time parsed");
// The panel payload the mod now sends: camera and ETA are filled, and the next
// maneuver sits right before the timestamp (fields -3/-2), after traffic light.
var panelPayload = string.Join("\u0001", "1", "LEFT", "300 м", "", "", "", "350 м", "12 км", "18 мин", "18:40", "0.42", "6", "GREEN", "RIGHT", "800 м", "17631111111111");
var panel = NaviModPayload.Parse(panelPayload, naviModNow);
Check(panel is not null, "NaviMod: panel with camera and eta parses");
Check(panel!.CameraDistanceMeters == 350 && panel.RemainingDistanceMeters == 12000 && panel.RemainingTimeSeconds == 1080,
    "NaviMod: camera and eta come from the panel fields, not from the notification");
Check(panel.NextManeuver == "Right" && panel.NextManeuverDistanceMeters == 800,
    "NaviMod: next maneuver is read right before the timestamp");
// The maneuver payload the mod sends while the Navigator is on screen: 17 fields,
// the exit number in field 4 and the next maneuver in 12/13. Fields 9/10 are the
// literal "null" the mod uses for empty numbers, and 14/15 stay empty.
var maneuverSentence = string.Join("\u0001", "1", "TURN_RIGHT", "2,4\u00A0км", "Вешняковская ул.",
    "", "", "", "3,5\u00A0км", "8\u00A0мин", "null", "null", "", "STRAIGHT", "700\u00A0м", "", "",
    "17631111111111");
var maneuverPayload = NaviModPayload.Parse(maneuverSentence, naviModNow);
Check(maneuverPayload is not null, "NaviMod: maneuver payload parses");
Check(maneuverPayload!.RemainingDistanceMeters == 3500 && maneuverPayload.RemainingTimeSeconds == 480,
    "NaviMod: eta comes from the maneuver payload slots");
Check(maneuverPayload.NextManeuver == "Straight" && maneuverPayload.NextManeuverDistanceMeters == 700,
    "NaviMod: next maneuver is read from the maneuver payload tail");
var roundaboutSentence = string.Join("\u0001", "1", "ENTER_ROUNDABOUT", "2,4 км", "Вешняковская ул.",
    "1", "", "", "3,5 км", "8 мин", "null", "null", "", "LEAVE_ROUNDABOUT", "", "", "",
    "17631111111111");
var roundaboutManeuver = NaviModPayload.Parse(roundaboutSentence, naviModNow);
Check(roundaboutManeuver is not null && roundaboutManeuver.RoundaboutExit == 1,
    "NaviMod: roundabout exit number comes from field 4");
// The mod names the maneuver "EXIT_ROUNDABOUT" while the car is taking the exit,
// which is exactly when the number is on screen; without this mapping the exit
// number was parsed but the group was never sent.
var exitRoundabout = NaviModPayload.Parse(
    roundaboutSentence.Replace("ENTER_ROUNDABOUT", "EXIT_ROUNDABOUT"), naviModNow);
Check(exitRoundabout is { Maneuver: "Roundabout", RoundaboutExit: 1 },
    "NaviMod: EXIT_ROUNDABOUT still carries the exit number");
Check(roundaboutManeuver!.NextManeuver is null,
    "NaviMod: a next maneuver identical to the current one stays hidden");
Check(NaviModPayload.Parse(string.Join("\u0001", "1", "LEFT", "300 м", "", "", "", "", "", "", "", "0.42", "6", "GREEN", "", "", "17631111111111"), naviModNow) is { NextManeuver: null },
    "NaviMod: empty next maneuver stays absent");
// Payload v2: fields 16/17 carry the lane set of the next intersection.
var v2Sentence = string.Join("\u0001", "1", "LEFT", "300 м", "", "LEFT90", "", "", "", "", "", "0.42", "6", "GREEN", "STRAIGHT", "800 м", "LEFT90;RIGHT90", "RIGHT90;", "17631111111111");
var v2 = NaviModPayload.Parse(v2Sentence, naviModNow);
Check(v2 is not null && v2.Lanes == "L", "NaviMod v2: the main lane set is still field 5");
Check(v2!.NextLanes == "L,R", "NaviMod v2: next lane set comes from fields 16/17");
Check(v2.NextManeuver == "Straight" && v2.NextManeuverDistanceMeters == 800,
    "NaviMod v2: next maneuver offsets follow the 18-field layout");
Check(v2.NextLanesObservedAtUnixMilliseconds == naviModNow, "NaviMod v2: next lanes carry their own freshness stamp");
var v2None = NaviModPayload.Parse(string.Join("\u0001", "1", "LEFT", "300 м", "", "LEFT90", "", "", "", "", "", "0.42", "6", "GREEN", "", "", "-", "", "17631111111111"), naviModNow);
Check(v2None is not null && v2None.NextLanes is null, "NaviMod v2: '-' means no next lane set, not a lane row");
var v2Old = NaviModPayload.Parse(string.Join("\u0001", "1", "LEFT", "300 м", "", "LEFT90", "", "", "", "", "", "0.42", "6", "GREEN", "", "", "17631111111111"), naviModNow);
Check(v2Old is not null && v2Old.NextLanes is null, "NaviMod v1 payload has no next lane set");
// Capability, not truthiness: the receiver must be able to tell a patched
// Navigator with the v2 mod from an older build, so the HUD can say what it
// does not get instead of silently showing nothing.
Check(v2.ModPayloadVersion == 2 && v2Old!.ModPayloadVersion == 1,
    "NaviMod: payload version distinguishes patched builds");
Check(naviMod.Source == "navimod" && naviMod.SourceTimestamp == 1763111111111, "NaviMod: source and diagnostic timestamp preserved");
Check(NaviModPayload.Parse("0\u0001UNKNOWN\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u00011763111111111", naviModNow) is null,
    "NaviMod: empty panel is not an active snapshot");
foreach (var (action, label) in new[] { ("HARD_LEFT", "LeftSharp"), ("SLIGHT_RIGHT", "RightWide"), ("UTURN_LEFT", "UTurnLeft"),
    ("TURN_LEFT", "Left"), ("TURN_RIGHT", "Right"), ("DRIVE_STRAIGHT", "Straight"),
    ("ENTER_ROUNDABOUT", "Roundabout"), ("EXIT_RIGHT", "Right"), ("EXIT_LEFT", "Left"),
    ("FORK_LEFT", "LeftFork"), ("FINISH", "Finish"),
    ("STRAIGHT", "Straight"), ("BOARD_FERRY", null), ("", null) })
    Check(NaviModPayload.MapManeuver(action) == label, "NaviMod: maneuver map " + action);
Check(NaviModPayload.ParseDistanceMeters("1,2 км") == 1200 && NaviModPayload.ParseDistanceMeters("300 м") == 300 &&
    NaviModPayload.ParseDistanceMeters("1 км 500 м") == 1500 && NaviModPayload.ParseDistanceMeters("на месте") is null,
    "NaviMod: distance strings parse");
Check(NaviModPayload.ParseDurationSeconds("1 ч 20 мин") == 4800 && NaviModPayload.ParseDurationSeconds("30 сек") == 30,
    "NaviMod: eta duration strings parse");
Check(NaviModPayload.ParseSpeedLimit("60 км/ч") == 60 && NaviModPayload.ParseSpeedLimit("90") == 90 &&
    NaviModPayload.ParseSpeedLimit("") is null, "NaviMod: speed limit strings parse");
Check(NaviModPayload.TranslateLanes(null, null) is null && NaviModPayload.TranslateLanes("null", null) is null,
    "NaviMod: absent lanes stay absent");
Check(NaviModPayload.TranslateLanes("1", "") is null,
    "NaviMod: a panel field that is not a lane list stays absent");
Check(NaviModPayload.TranslateLanes("S;L+S!;R!", "") == "S,L+S!,R!",
    "NaviMod: a payload that already speaks the grammar is passed through");
Check(NaviModPayload.TranslateLanes("STRAIGHT_AHEAD;UNKNOWN_DIRECTION;LEFT_SHIFT;RIGHT_FROM_LEFT", null) == "S,S,SHL,RFL",
    "NaviMod: every LaneDirection name maps, an unknown one keeps the straight arrow");
foreach (var (id, token) in new[] {
    ("context_lane_straightahead_large", "S"), ("context_lane_left45_large", "SL"),
    ("context_lane_left90_large", "L"), ("context_lane_left135_large", "L135"),
    ("context_lane_left180_small", "U"), ("context_lane_right45_large", "SR"),
    ("context_lane_right90_large", "R"), ("context_lane_right135_large", "R135"),
    ("context_lane_right180_small", "UR"), ("context_lane_leftshift_large", "SHL"),
    ("context_lane_rightshift_small", "SHR"),
    ("mapkit_styling_automotive_context_lane_leftfromright_small", "LFR"),
    ("mapkit_styling_automotive_context_lane_rightfromleft_large", "RFL") })
    Check(NaviModPayload.MapDirectionId(id) == token, "NaviMod: drawable id maps " + id);
var naviModUiPayload = "1\u0001\u0001\u0001\u0001" +
    "!context_lane_right90_large|context_lane_straightahead_large;" +
    "context_lane_left90_large;context_lane_straightahead_large\u0001;;context_lane_bus_ru" +
    "\u0001\u0001\u0001\u0001\u0001null\u0001null\u0001\u00011763111111111";
var naviModUi = NaviModPayload.Parse(naviModUiPayload, naviModNow);
Check(naviModUi is not null, "NaviMod: foreground balloon payload parses");
// The mod appends the next maneuver before the timestamp: "... | next | nextM | ts".
var naviModNextPayload = naviModUiPayload.Replace(
    "1763111111111", "TURN_LEFT\u0001250 м\u00011763111111111");
var naviModNext = NaviModPayload.Parse(naviModNextPayload, naviModNow);
Check(naviModNext is not null && naviModNext.NextManeuver == "Left" && naviModNext.NextManeuverDistanceMeters == 250,
    "NaviMod: next maneuver and its distance parsed");
Check(naviModUi!.Lanes == "R+S!~S,L,S:bus", "NaviMod: drawable ids become a G12 lane row");
Check(naviModUi.Maneuver is null && naviModUi.SpeedLimitKph == 0,
    "NaviMod: balloon payload carries lanes only");
// Roundabout: the exit number rides in field 4, the only field every other
// maneuver leaves empty, and reaches the HUD as G11.
var roundaboutPayload = "1\u0001ENTER_ROUNDABOUT\u0001300 м\u0001\u00012" +
    "\u0001\u0001\u0001\u0001\u0001null\u0001null\u0001\u0001\u0001\u00011763111111111";
var roundabout = NaviModPayload.Parse(roundaboutPayload, naviModNow);
Check(roundabout is not null && roundabout.Maneuver == "Roundabout" && roundabout.RoundaboutExit == 2,
    "NaviMod: a roundabout payload carries the exit number");
var roundaboutMessage = Esp32HudProtocol.EncodeSnapshot(roundabout!, naviModNow, 118, null);
var exitGroup = Group(roundaboutMessage, Esp32HudProtocolConstants.GroupG11_ROUNDABOUT_EXIT);
Check(exitGroup is { Length: 1 } && exitGroup[0] == 2,
    "ESP32 G11: the roundabout exit number is sent to the HUD");
var plainRoundabout = NaviModPayload.Parse(
    roundaboutPayload.Replace("\u00012\u0001", "\u0001\u0001"), naviModNow);
Check(plainRoundabout is not null && plainRoundabout.RoundaboutExit == 0,
    "NaviMod: an absent exit number stays zero");
NaviModState.Apply(naviModPayload, naviModNow);
Check(NaviModState.Fresh(naviModNow + 1000) is not null, "NaviMod: state is served while fresh");
var naviModPanelOnly = "1\u0001RIGHT\u000150 м\u0001\u0001\u0001\u0001130 м\u0001\u00015 км\u000112 мин\u0001\u0001null\u0001null\u0001\u00011763111111111";
NaviModState.Apply(naviModPanelOnly, naviModNow + 500);
var merged = NaviModState.Fresh(naviModNow + 1000);
Check(merged is not null && merged.Maneuver == "Right" && merged.Lanes == "R!,L+S,S:bus",
    "NaviMod: a panel update keeps fresh lanes from the balloon");
Check(NaviModState.Fresh(naviModNow + 4000) is { Lanes: not null, Maneuver: null },
    "NaviMod: lanes outlive the panel (the Navigator is silent between two lane panels)");
Check(NaviModState.Fresh(naviModNow + 130000) is null,
    "NaviMod: lanes expire after their safety TTL");
NaviModState.Apply(naviModPanelOnly, naviModNow + 4200);
var panelOnly = NaviModState.Fresh(naviModNow + 4400);
Check(panelOnly is not null && panelOnly.Maneuver == "Right", "NaviMod: a panel update keeps the maneuver");
Check(NaviModState.Fresh(naviModNow + 130000) is null,
    "NaviMod: lanes expire only by the safety TTL (an explicit '-' clears them right away)");
NaviModState.ApplySpeedLimit("60 км/ч", naviModNow + 4500);
Check(NaviModState.Fresh(naviModNow + 4600)!.SpeedLimitKph == 60, "NaviMod: speed limit broadcast merges into the snapshot");
var laneClear = "1\u0001\u0001\u0001\u0001-\u0001\u0001\u0001\u0001\u0001\u0001null\u0001null\u0001\u00011763111111112";
NaviModState.Apply(laneClear, naviModNow + 4700);
Check(NaviModState.Fresh(naviModNow + 4800) is { Lanes: not null },
    "NaviMod: '-' keeps the row during the grace period");
Check(NaviModState.Fresh(naviModNow + 8000) is null or { Lanes: null },
    "NaviMod: '-' hides the row after the grace period");
NaviModState.Apply(naviModUiPayload, naviModNow + 4900);
Check(NaviModState.Fresh(naviModNow + 5000)!.Lanes is not null,
    "NaviMod: a lane row arriving inside the grace period cancels the hide");

// A lane row belongs to one junction. Measured on a real run (2026-11-22): the
// Navigator dropped the panel when the maneuver became "Finish" and the mod sent
// no more rows, yet the app kept publishing the old set for 82 s — the HUD drew
// lanes that were no longer on screen. The action changing is the signal.
long jn = naviModNow + 300000;
string JnRow(string action, long ts) =>
    "1\u0001" + action + "\u0001500 м\u0001\u0001!RIGHT90;LEFT90|STRAIGHT_AHEAD\u0001\u0001\u0001300 м\u00015 км\u000112 мин\u0001\u0001null\u0001null\u0001\u0001" + ts;
NaviModState.Apply(JnRow("LEFT", jn), jn);
Check(NaviModState.Fresh(jn + 100)!.Lanes == "R!,L+S", "lanes: a row is adopted for the current maneuver");
// On the road the row can arrive before the maneuver is known (lane-only
// reports). The base must be adopted later, otherwise the row survives the
// whole route: measured on 2026-11-23 the row stayed 60+ s while the distance
// grew from 0 to 4000 m.
NaviModState.Apply(JnRow("LEFT", jn + 150).Replace("500 м", "3000 м")
    .Replace("!RIGHT90;LEFT90|STRAIGHT_AHEAD", ""), jn + 150);
Check(NaviModState.Fresh(jn + 200)!.Lanes is null,
    "lanes: the row is dropped when the junction recedes far behind");
NaviModState.Apply(JnRow("LEFT", jn + 400), jn + 400);
Check(NaviModState.Fresh(jn + 450)!.Lanes is not null, "lanes: a new row is adopted again");
NaviModState.Apply(JnRow("LEFT", jn + 500), jn + 500);
Check(NaviModState.Fresh(jn + 600)!.Lanes == "R!,L+S", "lanes: the same maneuver keeps the row");
// Measured on the road: after the junction the mod keeps sending the maneuver
// only (no row at all), so the check must not carry lanes in the new message.
NaviModState.Apply(JnRow("FINISH", jn + 1000).Replace("!RIGHT90;LEFT90|STRAIGHT_AHEAD", ""), jn + 1000);
Check(NaviModState.Fresh(jn + 1100)!.Lanes is null,
    "lanes: a new maneuver drops the row of the junction behind us");
NaviModState.Apply(JnRow("LEFT", jn + 2000), jn + 2000);
NaviModState.Apply(JnRow("LEFT", jn + 2500)
    .Replace("500 м", "900 м")
    .Replace("!RIGHT90;LEFT90|STRAIGHT_AHEAD", ""), jn + 2500);
Check(NaviModState.Fresh(jn + 2600)!.Lanes is null,
    "lanes: a repeated action past the junction drops the row by distance");

// The mod reports one guidance action in two shapes, alternating ~once a second:
// the panel carries the destination ETA (and the roundabout exit), the maneuver
// carries only the action and its distance. Replacing the stored snapshot
// wholesale made the HUD alternate with them — the remaining distance/time and
// the exit number blinked. Each value is now carried until it ages out.
long nv = naviModNow + 200000;
string NvPanel(long ts) => "d=0\u0001RIGHT\u000150 м\u0001Направо\u0001\u0001\u0001\u000121 км\u000139 мин\u000118:19\u00012.0E-5\u0001null\u0001\u0001\u0001\u0001\u0001\u0001" + ts;
string NvManeuver(long ts) => "d=1\u0001TURN_RIGHT\u000150 м\u0001\u0001\u0001\u0001\u0001\u0001\u0001null\u0001null\u0001\u0001\u0001\u0001\u0001\u0001" + ts;
Check(NaviModState.Apply(NvPanel(nv), nv), "NaviMod: the panel payload is accepted");
var nvPanelOnly = NaviModState.Fresh(nv + 100)!;
Check(nvPanelOnly.RemainingDistanceMeters == 21000 && nvPanelOnly.RemainingTimeSeconds == 2340,
    "NaviMod: the panel payload carries the destination ETA");
Check(NaviModState.Apply(NvManeuver(nv + 1000), nv + 1000), "NaviMod: the maneuver payload is accepted");
var nvAfterManeuver = NaviModState.Fresh(nv + 1100)!;
Check(nvAfterManeuver.RemainingDistanceMeters == 21000 && nvAfterManeuver.RemainingTimeSeconds == 2340,
    "NaviMod: the maneuver payload does not wipe the destination ETA");
Check(nvAfterManeuver.Maneuver == "Right" && nvAfterManeuver.NextTurnDistanceMeters == 50,
    "NaviMod: the maneuver payload keeps the same action and distance");
NaviModState.Apply(NvPanel(nv + 2000), nv + 2000);
var nvSecondPanel = NaviModState.Fresh(nv + 2100)!;
Check(nvSecondPanel.RemainingDistanceMeters == 21000,
    "NaviMod: the next panel brings the ETA back without a gap");
// An ETA that stops arriving must not be carried for ever.
for (int i = 0; i < 4; i++)
    NaviModState.Apply(NvManeuver(nv + 3000 + i * 1000), nv + 3000 + i * 1000);
Check(NaviModState.Fresh(nv + 7000) is { RemainingDistanceMeters: 0 },
    "NaviMod: a stale destination ETA is dropped after its TTL");

// The roundabout exit rides in the panel only; a bare roundabout maneuver must
// not clear it, and it must not follow the driver onto a different maneuver.
long rb = nv + 300000;
string RbPanel(long ts) => "d=0\u0001ENTER_ROUNDABOUT\u0001350 м\u0001\u00012\u0001\u0001\u0001\u0001\u0001null\u0001null\u0001\u0001\u0001\u0001\u0001\u0001" + ts;
string RbManeuver(long ts) => "d=1\u0001ENTER_ROUNDABOUT\u0001350 м\u0001\u0001\u0001\u0001\u0001\u0001\u0001null\u0001null\u0001\u0001\u0001\u0001\u0001\u0001" + ts;
NaviModState.Apply(RbPanel(rb), rb);
Check(NaviModState.Fresh(rb + 100)!.RoundaboutExit == 2, "NaviMod: the panel sets the roundabout exit");
NaviModState.Apply(RbManeuver(rb + 1000), rb + 1000);
Check(NaviModState.Fresh(rb + 1100)!.RoundaboutExit == 2,
    "NaviMod: a roundabout maneuver without the exit keeps the number");
NaviModState.Apply(NvPanel(rb + 2000), rb + 2000);
Check(NaviModState.Fresh(rb + 2100) is { RoundaboutExit: 0 },
    "NaviMod: the exit number does not follow onto a plain turn");
// The mod reads the digit from the maneuver view, which can live in another
// Navigator process than the one-hertz sender: the number then arrives on a
// single frame, while the ring takes far longer than the snapshot lifetime.
NaviModState.Apply(RbPanel(rb + 4000), rb + 4000);
for (int i = 0; i < 40; i++)
    NaviModState.Apply(RbManeuver(rb + 5000 + i * 1000), rb + 5000 + i * 1000);
Check(NaviModState.Fresh(rb + 44000) is { RoundaboutExit: 2, Maneuver: "Roundabout" },
    "NaviMod: the exit number survives a whole roundabout, not three seconds");
// The lane-only balloon broadcast carries no maneuver at all and arrives between
// the panel frames; it must not drop the digit either.
NaviModState.Apply(RbPanel(rb + 50000), rb + 50000);
NaviModState.Apply("d=1\u0001\u0001\u0001\u0001!context_lane_left180_large\u0001context_lane_left180_large;" +
    "\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001\u0001" + (rb + 51000), rb + 51000);
Check(NaviModState.Fresh(rb + 51500) is { RoundaboutExit: 2 },
    "NaviMod: a lane-only frame keeps the exit number");
var naviModEncoded = Esp32HudProtocol.EncodeState(naviMod!, true, naviModNow + 100, 200);
var naviModG1 = Group(naviModEncoded, Esp32HudProtocolConstants.GroupG1_MANEUVER);
Check(naviModG1 is { Length: 5 } && naviModG1[0] == Esp32HudProtocolConstants.MANEUVER_KIND_RIGHT &&
    BinaryPrimitives.ReadUInt32LittleEndian(naviModG1.AsSpan(1)) == 150,
    "NaviMod: payload becomes a G1 maneuver on the wire");
var naviModG12 = Group(naviModEncoded, Esp32HudProtocolConstants.GroupG12_LANES_V2);
Check(naviModG12 is { Length: 10 } && naviModG12[0] == 3 &&
    BinaryPrimitives.ReadUInt16LittleEndian(naviModG12.AsSpan(1)) == 0x0040 &&
    naviModG12[3] == 0x80 &&
    BinaryPrimitives.ReadUInt16LittleEndian(naviModG12.AsSpan(4)) == 0x0005 &&
    BinaryPrimitives.ReadUInt16LittleEndian(naviModG12.AsSpan(7)) == 0x0001 &&
    naviModG12[9] == Esp32HudProtocolConstants.LANE_KIND_BUS,
    "NaviMod: lanes become a G12 v2 panel with recommendation and lane kind");
Check(HasGroup(naviModEncoded, Esp32HudProtocolConstants.GroupG6_CAMERA) &&
      HasGroup(naviModEncoded, Esp32HudProtocolConstants.GroupG8_REMAINING) &&
      !HasGroup(naviModEncoded, Esp32HudProtocolConstants.GroupG5_SPEED_LIMIT),
    "NaviMod: camera and eta encoded, no speed limit without its broadcast");

Console.WriteLine($"PASS: {checks} head-unit protocol/transport/recovery checks");

