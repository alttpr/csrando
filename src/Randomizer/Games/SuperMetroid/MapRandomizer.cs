namespace Randomizer.Games.SuperMetroid;

using System;
using System.Collections.Generic;
using System.Linq;
using Randomizer.Games.SuperMetroid.Model;
using Randomizer.Graph;
using SolTechnology.Avro;

public class MapRandomizer
{
    private readonly JsonReader _reader;
    private readonly World _world;
    private readonly PRNG _prng;

    public MapRandomizer(JsonReader reader, World world, PRNG prng)
    {
        _world = world;
        _reader = reader;
        _prng = prng;
    }

    public void Randomize()
    {
        // Try to load the map 5 times, validating each attempt against a set of criteria
        // to ensure the map is valid to our constraints

        Map? map = null;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            map = LoadMap();
            if (map != null && ValidateMap(map))
            {
                break;
            }
            map = null;
        }

        if (map == null)
        {
            Console.WriteLine("Failed to find a valid map after 5 attempts");
            return;
        }

        var mapInfo = new MapInfo(map, _reader.RoomGeometries);

        var connections = CreateConnections(map);

        (string, string)[] keepDoors = [
            ("Bomb Torizo Room", "Left Door"),
        ];


        // Patch out all colored and gray doors
        foreach (var room in _reader.Rooms)
        {
            foreach (var node in room.Nodes)
            {
                if (keepDoors.Contains((room.Name, node.Name)))
                {
                    continue;
                }

                if (node.NodeType == "door" && node.NodeSubType != "blue" && node.NodeSubType != "elevator")
                {
                    node.NodeSubType = "blue";
                    node.Locks = null;
                }
            }
        }

        _reader.Connections = [new ConnectionCollection(connections.ToArray())];
        _world.Map = map;
        _world.MapInfo = mapInfo;
    }

    private bool ValidateMap(Map map)
    {
        // Check if mother brains exit is connected to a valid path (i.e a proper door and not a doorless transition)
        //
        // The ROM writer installs a grey boss-gate door on the far side of Mother Brain's Right Door and a
        // permanently closed door on the far side of the Left Blast Door. Both PLMs are placed at the door cap
        // position of the connected room's door, so that door must be a real door (blue/red/green/yellow/gray/eye)
        // with a known door cap position. Doorless transitions (doorways, morph passages, vertical shafts,
        // closed walls, elevators, sand falls) have nowhere to put the PLM and would leave Mother Brain ungated.
        var motherBrain = _reader.Rooms.Find(r => r.Name == "Mother Brain Room");
        if (motherBrain == null)
        {
            return false;
        }

        string[] motherBrainDoors = ["Left Blast Door", "Right Door"];
        foreach (var doorName in motherBrainDoors)
        {
            var node = Array.Find(motherBrain.Nodes, n => n.Name == doorName);
            if (node == null)
            {
                return false;
            }

            var otherNode = FindConnectedDoorNode(map, motherBrain, node, out var otherRoom);
            if (otherNode == null || otherRoom == null)
            {
                Console.WriteLine($"Rejecting map: {motherBrain.Name}:{node.Name} has no resolvable connection");
                return false;
            }

            if (!IsProperDoor(otherRoom, otherNode))
            {
                Console.WriteLine($"Rejecting map: {motherBrain.Name}:{node.Name} connects to {otherRoom.Name}:{otherNode.Name} ({otherNode.NodeType}/{otherNode.NodeSubType}), which is not a proper door");
                return false;
            }
        }

        return true;
    }

    // A door that a door-cap PLM can be written onto: a regular (possibly colored) door with a known cap position.
    private bool IsProperDoor(Room room, Node node)
    {
        if (node.NodeType != "door")
        {
            return false;
        }

        if (node.NodeSubType is not ("blue" or "red" or "green" or "yellow" or "gray" or "eye"))
        {
            return false;
        }

        return _reader.DoorPLMMaps.Any(d => d.RoomId == room.Id && d.NodeId == node.Id);
    }

    // Follow the map connection leaving the given door node and resolve the door node on the other side.
    private Node? FindConnectedDoorNode(Map map, Room room, Node node, out Room? otherRoom)
    {
        otherRoom = null;

        var exitPtr = ParseNodeAddress(node);
        var geo = _reader.RoomGeometries.Find(r => r.room_id == room.Id);
        if (geo == null)
        {
            return null;
        }

        var doorId = Array.FindIndex(geo.doors, d => d.exit_ptr == exitPtr);
        if (doorId < 0)
        {
            return null;
        }

        int otherRoomId = -1;
        int otherDoorId = -1;
        for (int i = 0; i < map.conn_from_room_id.Count; i++)
        {
            if (map.conn_from_room_id[i] == room.Id && map.conn_from_door_id[i] == doorId)
            {
                otherRoomId = map.conn_to_room_id[i];
                otherDoorId = map.conn_to_door_id[i];
                break;
            }

            if (map.conn_bidirectional[i] && map.conn_to_room_id[i] == room.Id && map.conn_to_door_id[i] == doorId)
            {
                otherRoomId = map.conn_from_room_id[i];
                otherDoorId = map.conn_from_door_id[i];
                break;
            }
        }

        if (otherRoomId < 0)
        {
            return null;
        }

        var otherGeo = _reader.RoomGeometries.Find(r => r.room_id == otherRoomId);
        if (otherGeo == null || otherDoorId < 0 || otherDoorId >= otherGeo.doors.Length)
        {
            return null;
        }

        var otherExitPtr = otherGeo.doors[otherDoorId].exit_ptr;
        if (!otherExitPtr.HasValue)
        {
            return null;
        }

        otherRoom = _reader.Rooms.Find(r => r.Id == otherRoomId);
        return otherRoom == null ? null : Array.Find(otherRoom.Nodes, n => n.NodeAddress != null && ParseNodeAddress(n) == otherExitPtr.Value);
    }

    private static int ParseNodeAddress(Node node) =>
        int.Parse(node.NodeAddress?[2..] ?? "0", System.Globalization.NumberStyles.HexNumber);

    private IEnumerable<Connection> CreateConnections(Map map)
    {
        var connections = new List<Connection>();
        for (int i = 0; i < map.conn_from_door_id.Count; i++)
        {
            var bidirectional = map.conn_bidirectional[i];
            var fromRoomId = map.conn_from_room_id[i];
            var toRoomId = map.conn_to_room_id[i];

            var fromRoom = _reader.Rooms.Find(r => r.Id == fromRoomId);
            var toRoom = _reader.Rooms.Find(r => r.Id == toRoomId);

            var fromDoorId = map.conn_from_door_id[i];
            var toDoorId = map.conn_to_door_id[i];

            var fromGeo = _reader.RoomGeometries.Where(r => r.room_id == fromRoomId).First();
            var toGeo = _reader.RoomGeometries.Where(r => r.room_id == toRoomId).First();

            var fromGeoDoor = fromGeo.doors[fromDoorId];
            var toGeoDoor = toGeo.doors[toDoorId];

            if (fromRoom == null || toRoom == null)
            {
                // Check if sandfall
                if (bidirectional == false)
                {
                    // Try to match with room geometry data
                    var toRoomGeometry = _reader.RoomGeometries.Find(r => r.doors.Any(d => d.entrance_ptr == toGeoDoor.entrance_ptr));
                    if (toRoomGeometry != null)
                    {
                        toRoom = _reader.Rooms.Find(r => r.Name == toRoomGeometry.name);
                    }
                }
            }

            if (fromRoom == null || toRoom == null)
            {
                Console.WriteLine($"Failed to find room for door {fromGeoDoor} -> {toGeoDoor}");
                continue;
            }

            if (!fromGeoDoor.exit_ptr.HasValue)
            {
                Console.WriteLine($"Skipping door with missing exit pointer: {fromGeoDoor} -> {toGeoDoor} ({fromRoom.Name} -> {toRoom.Name})");
                continue;
            }

            var fromExitPtr = fromGeoDoor.exit_ptr.Value;
            var toExitPtr = toGeoDoor.exit_ptr ?? 0;

            var fromNode = fromRoom.Nodes.Where(n => int.Parse(n.NodeAddress?[2..] ?? "0", System.Globalization.NumberStyles.HexNumber) == fromExitPtr).FirstOrDefault();
            var toNode = toRoom.Nodes.Where(n => int.Parse(n.NodeAddress?[2..] ?? "0", System.Globalization.NumberStyles.HexNumber) == toExitPtr).FirstOrDefault();

            if (toNode == null && bidirectional == false)
            {
                // Try to get the first sandfall entrance
                toNode = toRoom.Nodes.Where(n => n.NodeType == "entrance" && n.NodeSubType == "sandpit").FirstOrDefault();
                Console.WriteLine($"Warning: could not find exit pointer {toExitPtr:X} in room {toRoom.Name}, falling back to sandfall entrance {toNode?.Name}");
            }

            if (fromNode is null || toNode is null)
            {
                if (fromRoom.Name == "Pants Room" && toRoom.Name == "Pants Room")
                {
                    // Don't warn about this vanilla connection
                    continue;
                }
                Console.WriteLine($"Failed to resolve nodes for door {fromGeoDoor} -> {toGeoDoor} ({fromRoom.Name} -> {toRoom.Name})");
                continue;
            }

            string fromOrientation = fromNode.DoorOrientation ?? string.Empty;
            string toOrientation = toNode.DoorOrientation ?? string.Empty;

            static string MapDoorType(string orientation) => orientation switch
            {
                "left" or "right" => "HorizontalDoor",
                "up" or "down" => "VerticalDoor",
                string direction => throw new Exception($"Unknown direction {direction}")
            };

            static string MapNodeOrientation(string orientation) => orientation switch
            {
                "left" => "left",
                "right" => "right",
                "up" => "top",
                "down" => "bottom",
                string direction => throw new Exception($"Unknown direction {direction}")
            };

            var fromConnection = new Connection
            (
                MapDoorType(fromOrientation),
                bidirectional ? "Bidirectional" : "Forward",
                $"From {fromRoom.Name}:{fromNode.Name} to {toRoom.Name}:{toNode.Name}",
                [
                    new(
                        fromRoom.Area,
                        fromRoom.SubArea,
                        fromRoom.Id,
                        fromRoom.Name,
                        fromNode.Id,
                        fromNode.Name,
                        MapNodeOrientation(fromOrientation),
                        null,
                        null
                    ),
                    new(
                        toRoom.Area,
                        toRoom.SubArea,
                        toRoom.Id,
                        toRoom.Name,
                        toNode.Id,
                        toNode.Name,
                        MapNodeOrientation(toOrientation),
                        null,
                        null
                    ),
                ],
                null,
                null
            );

            connections.Add(fromConnection);


            Console.WriteLine($"Connecting {fromRoom.Name}:{fromNode.Name} to {toRoom.Name}:{toNode.Name}");

        }

        return connections;
    }

    private Map? LoadMap()
    {
        var path = Path.Combine(JsonReader.DataRoot, "maps");
        var allMaps = Directory.GetFiles(path, "*.avro", SearchOption.AllDirectories).Order();
        var avroFile = _prng.GetRandomElement(allMaps);
        var maps = AvroConvert.Deserialize<IEnumerable<Map>>(File.ReadAllBytes(avroFile));
        var map = _prng.GetRandomElement(maps);
        return map;

    }
}
