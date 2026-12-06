using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

// IMPORTANT: keep the old order, new entries only at the end (the enum is serialized as an int).
public enum DungeonType { Cavern, prison, WindingHaull, Chambers }
public enum ChamberShape { Rectangle, Ellipse, Cross, Blob }

[System.Serializable]
public class HiddenChamber
{
    public Vector2Int center;
    public Vector2Int secretDoor;
    [HideInInspector] public List<Vector2Int> tiles = new List<Vector2Int>();
}

/// <summary>One line in the "Exit Points" list: what to spawn, which way it leads, and how many.</summary>
[System.Serializable]
public class ExitPointSettings
{
    public string label = "Stairs";
    [Tooltip("Prefab with a trigger Collider2D. A StairExit component is added automatically if missing.")]
    public GameObject prefab;
    [Tooltip("Down = go deeper (depth +1), Up = go back up (depth -1)")]
    public ExitDirection direction = ExitDirection.Down;
    [Range(0, 10)] public int count = 1;
}

/// <summary>An exit that was actually placed on the map.</summary>
[System.Serializable]
public class PlacedExit
{
    public Vector2Int position;
    public ExitDirection direction;
    public bool hasDirection = true;
    [System.NonSerialized] public GameObject prefab;
}

/// <summary>
/// Procedural dungeon generator.
/// Everything is generated on an integer grid (data first), then instantiated in batches.
/// No physics queries and no TileSpawner needed anymore.
/// </summary>
public class DungeonManager : MonoBehaviour
{
    // ------------------------------------------------------------------ SETTINGS

    [Header("   ++++  Seed ++++")]
    [Tooltip("Tick to get a new map each run. Untick and set a seed to reproduce a map (great for bug reports).")]
    public bool useRandomSeed = true;
    public int seed = 12345;

    [Space]
    [Header("   ++++  Dungeon Settings ++++")]
    [Tooltip("Determine if we want to use the rounded edges prefabs on top of the walls or not to simulate a dungeon corner")]
    [SerializeField] bool useRoundEdges = false;
    [SerializeField, Range(3, 27), FormerlySerializedAs("maxRoomSize")] int maxWalkLength = 9;
    [SerializeField, Range(3, 27), FormerlySerializedAs("minRoomSize")] int minWalkLength = 3;
    [Tooltip("WindingHaull only: chance (%) that a walk ends WITHOUT a chamber")]
    [SerializeField, Range(0, 100), FormerlySerializedAs("windingHaullPecent")] int windingHaullPercent = 50;
    [Tooltip("Decides which type of Dungeon we want")]
    public DungeonType type;
    [Tooltip("The map never grows further than this from the start tile (prevents runaway maps)")]
    [Range(20, 300)] public int mapHalfExtent = 80;

    [Header("   ++++  Chambers (big rooms) ++++")]
    [Tooltip("Carve a roomy area around the player start")]
    [SerializeField] bool carveStartRoom = true;
    [Range(1, 5)] public int corridorWidth = 1;
    [Tooltip("Normal chamber size in tiles (full width/height, not radius)")]
    [Range(3, 41)] public int chamberMinSize = 7;
    [Range(3, 41)] public int chamberMaxSize = 15;
    [Tooltip("Chance (%) that a chamber is a GIANT one")]
    [Range(0, 100)] public float giantChamberChance = 20;
    [Tooltip("Size multiplier applied to giant chambers")]
    [Range(1f, 3f)] public float giantChamberMultiplier = 1.8f;
    [Tooltip("Cavern only: extra organic blob chambers carved on top of the cave walk")]
    [Range(0, 10)] public int caveChamberCount = 3;

    [Header("   ++++  Hidden Chambers ++++")]
    [Range(0, 10)] public int hiddenChamberCount = 2;
    [Range(3, 25)] public int hiddenMinSize = 5;
    [Range(3, 25)] public int hiddenMaxSize = 11;
    [Tooltip("Length of the secret tunnel between the secret door and the chamber")]
    [Range(1, 8)] public int hiddenTunnelMin = 2;
    [Range(1, 8)] public int hiddenTunnelMax = 4;
    [Tooltip("Minimum empty tiles between a hidden chamber and any other floor (wall thickness)")]
    [Range(1, 4)] public int hiddenPadding = 2;
    [Range(10, 1000)] public int hiddenPlacementAttempts = 200;
    [Range(1, 6)] public int lootPerHiddenChamber = 2;
    [Range(0, 6)] public int guardsPerHiddenChamber = 1;

    [Header("   ++++  Exit Points (stairs up / down) ++++")]
    [Tooltip("Every entry spawns 'count' copies of 'prefab' leading Up or Down.")]
    public ExitPointSettings[] exitPoints = { new ExitPointSettings() };
    [Tooltip("Exits are never closer than this (walking distance in tiles) to the player start")]
    [Range(0, 80)] public int exitMinDistanceFromStart = 12;
    [Tooltip("Minimum distance (tiles, Manhattan) between two exits")]
    [Range(0, 80)] public int exitMinSpacing = 10;
    [Tooltip("Exits are picked among the farthest X% of eligible tiles (100 = anywhere)")]
    [Range(1, 100)] public int exitFarPercent = 40;

    [Header("   ++++  Prefabs Settings ++++")]
    [Space]
    public GameObject[] randomItemsPrefabs;
    public GameObject[] randomEnemiesPrefabs;
    [Tooltip("list of rounded edges tiles (16 entries, indexed by bit value 0..15)")]
    public GameObject[] roundEdgesWallPrefabs;
    [Space]
    public GameObject wallprefabs;
    public GameObject floorprefabs;
    [Tooltip("LEGACY single exit without up/down. Leave empty if you use the Exit Points list.")]
    public GameObject exitDoorPrefab;
    [Tooltip("Looks like a wall but can be revealed (add the SecretDoor script to it). Falls back to the wall prefab.")]
    public GameObject secretDoorPrefab;
    [Tooltip("Guaranteed rewards inside hidden chambers")]
    public GameObject[] hiddenLootPrefabs;

    [Header("   ++++  Tiles Holders Settings ++++")]
    [Space]
    public GameObject tilesHolder;
    public GameObject wallsHolder;
    public GameObject itemsHolder;

    [Header("    ++++ Floors Settings ++++")]
    [Space]
    public int totalFloorCount = 400;
    [Range(0, 100)] public float itemSpawnPercent;
    [Range(0, 100)] public float enemySpawnPercent;
    [Tooltip("No enemies closer than this (in tiles) to the player start")]
    [Range(0, 15)] public int enemySafeRadius = 5;

    [Header("    ++++ Performance ++++")]
    [Min(50)] public int tilesPerFrame = 400;

    [HideInInspector] public float minX, maxX, minY, maxY;

    // ------------------------------------------------------------------ PUBLIC STATE

    public int CurrentSeed { get; private set; }
    public bool Generated { get; private set; }
    public readonly List<PlacedExit> placedExits = new List<PlacedExit>();
    public readonly List<HiddenChamber> hiddenChambers = new List<HiddenChamber>();
    public event System.Action OnDungeonGenerated;

    // ------------------------------------------------------------------ PRIVATE STATE

    static readonly Vector2Int[] Dirs = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };
    const int MaxIterations = 200000;

    System.Random rng;
    float noiseOffset;
    readonly HashSet<Vector2Int> exitTiles = new HashSet<Vector2Int>();

    readonly List<Vector2Int> floorList = new List<Vector2Int>();      // main (reachable) floor, ordered
    readonly HashSet<Vector2Int> floorSet = new HashSet<Vector2Int>(); // ALL floor: main + hidden
    readonly HashSet<Vector2Int> secretDoors = new HashSet<Vector2Int>();
    readonly Dictionary<Vector2Int, GameObject> floorObjects = new Dictionary<Vector2Int, GameObject>();

    // ------------------------------------------------------------------ UNITY

    private void Start()
    {
        CurrentSeed = useRandomSeed ? Random.Range(int.MinValue, int.MaxValue) : seed + FloorState.Depth;
        rng = new System.Random(CurrentSeed);
        noiseOffset = (CurrentSeed & 0xFFFF) * 0.01f;
        Debug.Log("<b>Dungeon seed:</b> " + CurrentSeed + "  |  depth: " + FloorState.Depth);

        tilesHolder = Holder(tilesHolder, "TilesHolder");
        wallsHolder = Holder(wallsHolder, "WallsHolder");
        itemsHolder = Holder(itemsHolder, "ItemsHolder");

        switch (type)
        {
            case DungeonType.Cavern:
                CaveWalker();
                break;
            case DungeonType.prison:
                ChamberWalker(alwaysChamber: true, randomShapes: false);
                break;
            case DungeonType.WindingHaull:
                ChamberWalker(alwaysChamber: false, randomShapes: true);
                break;
            case DungeonType.Chambers:
                ChamberWalker(alwaysChamber: true, randomShapes: true);
                break;
        }

        PlaceHiddenChambers();
        PickExits();
        StartCoroutine(SpawnDungeon());
    }

    private void Update()
    {
        if (Application.isEditor && Input.GetKeyDown(KeyCode.Backspace))
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    // ------------------------------------------------------------------ RANDOM HELPERS (seeded)

    int Rand(int minInclusive, int maxInclusive)
    {
        if (maxInclusive < minInclusive) maxInclusive = minInclusive;
        return rng.Next(minInclusive, maxInclusive + 1);
    }

    bool Roll(float percent) { return rng.NextDouble() * 100.0 < percent; }
    Vector2Int RandomDir() { return Dirs[rng.Next(Dirs.Length)]; }
    ChamberShape RandomShape() { return (ChamberShape)rng.Next(4); }
    static Vector3 ToWorld(Vector2Int p) { return new Vector3(p.x, p.y, 0f); }

    bool InBounds(Vector2Int p)
    {
        return Mathf.Abs(p.x) <= mapHalfExtent && Mathf.Abs(p.y) <= mapHalfExtent;
    }

    GameObject Holder(GameObject current, string holderName)
    {
        if (current != null) return current;
        GameObject go = new GameObject(holderName);
        go.transform.SetParent(transform);
        return go;
    }

    // ------------------------------------------------------------------ MAIN MAP GENERATORS

    bool AddFloor(Vector2Int p)
    {
        if (!InBounds(p)) return false;
        if (floorSet.Add(p)) floorList.Add(p);
        return true;
    }

    /// <summary>Organic cave: a drunkard's walk, then a few blob chambers to open it up.</summary>
    void CaveWalker()
    {
        Vector2Int pos = Vector2Int.zero;
        AddFloor(pos);
        if (carveStartRoom) CarveShape(pos, 7, 7, ChamberShape.Blob);

        int safety = 0;
        while (floorList.Count < totalFloorCount && safety++ < MaxIterations)
        {
            Vector2Int next = pos + RandomDir();
            if (!InBounds(next)) continue;
            pos = next;
            AddFloor(pos);
        }

        for (int i = 0; i < caveChamberCount && floorList.Count > 0; i++)
        {
            Vector2Int center = floorList[rng.Next(floorList.Count)];
            CarveChamber(center, ChamberShape.Blob);
        }
    }

    /// <summary>
    /// Prison / WindingHaull / Chambers: walk a corridor, carve a chamber at its end, repeat.
    /// </summary>
    void ChamberWalker(bool alwaysChamber, bool randomShapes)
    {
        Vector2Int pos = Vector2Int.zero;
        AddFloor(pos);
        if (carveStartRoom) CarveShape(pos, 7, 7, randomShapes ? ChamberShape.Ellipse : ChamberShape.Rectangle);

        int safety = 0;
        while (floorList.Count < totalFloorCount && safety++ < MaxIterations)
        {
            pos = TakeAHike(pos);

            if (alwaysChamber || Roll(100 - windingHaullPercent))
                CarveChamber(pos, randomShapes ? RandomShape() : ChamberShape.Rectangle);
        }
    }

    Vector2Int TakeAHike(Vector2Int pos)
    {
        Vector2Int dir = RandomDir();
        int length = Rand(minWalkLength, maxWalkLength);

        for (int i = 0; i < length; i++)
        {
            Vector2Int next = pos + dir;
            if (!InBounds(next)) break; // hit the map edge, the next call picks a new direction
            pos = next;
            CarveCorridorTile(pos, dir);
        }
        return pos;
    }

    void CarveCorridorTile(Vector2Int pos, Vector2Int dir)
    {
        Vector2Int perp = new Vector2Int(-dir.y, dir.x);
        int start = -(corridorWidth - 1) / 2;
        for (int w = 0; w < corridorWidth; w++)
            AddFloor(pos + perp * (start + w));
    }

    void CarveChamber(Vector2Int center, ChamberShape shape)
    {
        float mult = Roll(giantChamberChance) ? giantChamberMultiplier : 1f;
        int width = Mathf.RoundToInt(Rand(chamberMinSize, chamberMaxSize) * mult);
        int height = Mathf.RoundToInt(Rand(chamberMinSize, chamberMaxSize) * mult);
        CarveShape(center, width, height, shape);
    }

    void CarveShape(Vector2Int center, int width, int height, ChamberShape shape)
    {
        int hw = Mathf.Max(1, width / 2);
        int hh = Mathf.Max(1, height / 2);
        foreach (Vector2Int t in ShapeTiles(center, hw, hh, shape))
            AddFloor(t);
    }

    List<Vector2Int> ShapeTiles(Vector2Int c, int hw, int hh, ChamberShape shape)
    {
        List<Vector2Int> tiles = new List<Vector2Int>();
        for (int x = -hw; x <= hw; x++)
        {
            for (int y = -hh; y <= hh; y++)
            {
                float nx = x / (float)hw;
                float ny = y / (float)hh;
                float dist = nx * nx + ny * ny; // 1 = on the ellipse border
                bool inside = false;

                switch (shape)
                {
                    case ChamberShape.Rectangle:
                        inside = true;
                        break;
                    case ChamberShape.Ellipse:
                        inside = dist <= 1f;
                        break;
                    case ChamberShape.Cross:
                        inside = Mathf.Abs(x) <= Mathf.Max(1, hw / 3) || Mathf.Abs(y) <= Mathf.Max(1, hh / 3);
                        break;
                    case ChamberShape.Blob:
                        float n = Mathf.PerlinNoise((c.x + x) * 0.35f + noiseOffset, (c.y + y) * 0.35f + noiseOffset);
                        inside = dist <= 0.55f + n * 0.7f; // ragged border, solid core
                        break;
                }

                if (inside) tiles.Add(c + new Vector2Int(x, y));
            }
        }
        return tiles;
    }

    // ------------------------------------------------------------------ HIDDEN CHAMBERS

    void PlaceHiddenChambers()
    {
        int placed = 0, attempts = 0;
        while (placed < hiddenChamberCount && attempts++ < hiddenPlacementAttempts)
        {
            if (TryPlaceHiddenChamber()) placed++;
        }
        if (placed < hiddenChamberCount)
            Debug.LogWarning("Only " + placed + "/" + hiddenChamberCount + " hidden chambers fit. Increase map extent / attempts or lower sizes/padding.");
    }

    /// <summary>
    /// Pick a main floor tile + a direction. The wall tile in front becomes the SECRET DOOR,
    /// behind it a short tunnel leads to a chamber that is otherwise completely sealed.
    /// </summary>
    bool TryPlaceHiddenChamber()
    {
        if (floorList.Count == 0) return false;

        Vector2Int origin = floorList[rng.Next(floorList.Count)];
        Vector2Int dir = RandomDir();
        Vector2Int perp = new Vector2Int(-dir.y, dir.x);
        Vector2Int door = origin + dir;

        // the door must sit flush inside a straight wall
        if (floorSet.Contains(door) || floorSet.Contains(door + perp) || floorSet.Contains(door - perp))
            return false;

        int tunnel = Rand(hiddenTunnelMin, hiddenTunnelMax);
        int hw = Mathf.Max(1, Rand(hiddenMinSize, hiddenMaxSize) / 2);
        int hh = Mathf.Max(1, Rand(hiddenMinSize, hiddenMaxSize) / 2);
        int halfAlong = dir.x != 0 ? hw : hh;
        Vector2Int center = door + dir * (tunnel + halfAlong + 1);

        // tunnel
        List<Vector2Int> tunnelTiles = new List<Vector2Int>();
        for (int i = 1; i <= tunnel; i++)
        {
            Vector2Int t = door + dir * i;
            if (!InBounds(t) || !IsAreaFree(t, 1)) return false;
            tunnelTiles.Add(t);
        }

        // chamber
        List<Vector2Int> tiles = ShapeTiles(center, hw, hh, RandomShape());
        HashSet<Vector2Int> tileSet = new HashSet<Vector2Int>(tiles);
        if (!tileSet.Contains(tunnelTiles[tunnelTiles.Count - 1] + dir)) return false; // tunnel must touch the chamber
        foreach (Vector2Int t in tiles)
        {
            if (!InBounds(t) || !IsAreaFree(t, hiddenPadding)) return false;
        }

        // commit
        secretDoors.Add(door);
        foreach (Vector2Int t in tunnelTiles) floorSet.Add(t);
        foreach (Vector2Int t in tiles) floorSet.Add(t);

        HiddenChamber data = new HiddenChamber { center = center, secretDoor = door, tiles = tiles };
        hiddenChambers.Add(data);
        return true;
    }

    bool IsAreaFree(Vector2Int p, int radius)
    {
        for (int dx = -radius; dx <= radius; dx++)
            for (int dy = -radius; dy <= radius; dy++)
                if (floorSet.Contains(new Vector2Int(p.x + dx, p.y + dy)))
                    return false;
        return true;
    }

    // ------------------------------------------------------------------ EXIT

    /// <summary>
    /// Places every exit from the Exit Points list: far from the start (BFS distance),
    /// spaced apart from each other, always on reachable main-map floor.
    /// </summary>
    void PickExits()
    {
        placedExits.Clear();
        exitTiles.Clear();

        Dictionary<Vector2Int, int> dist = new Dictionary<Vector2Int, int> { { Vector2Int.zero, 0 } };
        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        queue.Enqueue(Vector2Int.zero);

        while (queue.Count > 0)
        {
            Vector2Int c = queue.Dequeue();
            foreach (Vector2Int d in Dirs)
            {
                Vector2Int n = c + d;
                if (!floorSet.Contains(n) || dist.ContainsKey(n)) continue;
                dist[n] = dist[c] + 1;
                queue.Enqueue(n);
            }
        }

        List<KeyValuePair<Vector2Int, int>> all = new List<KeyValuePair<Vector2Int, int>>(dist);
        all.RemoveAll(kv => kv.Key == Vector2Int.zero);
        all.Sort((a, b) => b.Value.CompareTo(a.Value)); // farthest first

        List<Vector2Int> candidates = new List<Vector2Int>();
        foreach (KeyValuePair<Vector2Int, int> kv in all)
            if (kv.Value >= exitMinDistanceFromStart) candidates.Add(kv.Key);
        if (candidates.Count == 0) // tiny map: ignore the distance rule
            foreach (KeyValuePair<Vector2Int, int> kv in all) candidates.Add(kv.Key);
        if (candidates.Count == 0)
        {
            Debug.LogError("No floor available for exits.");
            return;
        }

        int pool = Mathf.Clamp(candidates.Count * exitFarPercent / 100, 1, candidates.Count);

        if (exitDoorPrefab != null)
            TryPlaceExit(candidates, pool, exitDoorPrefab, ExitDirection.Down, false);

        if (exitPoints == null) return;
        foreach (ExitPointSettings setting in exitPoints)
        {
            if (setting == null || setting.prefab == null) continue;
            for (int i = 0; i < setting.count; i++)
                TryPlaceExit(candidates, pool, setting.prefab, setting.direction, true);
        }
    }

    bool TryPlaceExit(List<Vector2Int> candidates, int pool, GameObject prefab, ExitDirection dir, bool hasDirection)
    {
        Vector2Int tile = Vector2Int.zero;
        bool found = false;

        // 1) random pick among the farthest tiles
        for (int attempt = 0; attempt < 100 && !found; attempt++)
        {
            Vector2Int c = candidates[rng.Next(pool)];
            if (IsExitSpotFree(c)) { tile = c; found = true; }
        }
        // 2) otherwise the farthest tile that still respects the spacing
        for (int i = 0; i < candidates.Count && !found; i++)
        {
            if (IsExitSpotFree(candidates[i])) { tile = candidates[i]; found = true; }
        }

        if (!found)
        {
            Debug.LogWarning("Could not place exit '" + prefab.name + "' (" + dir + "). Lower exitMinSpacing or raise totalFloorCount.");
            return false;
        }

        exitTiles.Add(tile);
        placedExits.Add(new PlacedExit { position = tile, direction = dir, hasDirection = hasDirection, prefab = prefab });
        return true;
    }

    bool IsExitSpotFree(Vector2Int c)
    {
        foreach (Vector2Int e in exitTiles)
            if (Mathf.Abs(e.x - c.x) + Mathf.Abs(e.y - c.y) < exitMinSpacing) return false;
        return true;
    }

    // ------------------------------------------------------------------ INSTANTIATION

    IEnumerator SpawnDungeon()
    {
        int budget = 0;

        // bounds (kept public for cameras / minimaps, same as before)
        minX = minY = float.MaxValue;
        maxX = maxY = float.MinValue;
        foreach (Vector2Int p in floorSet)
        {
            if (p.x < minX) minX = p.x;
            if (p.x > maxX) maxX = p.x;
            if (p.y < minY) minY = p.y;
            if (p.y > maxY) maxY = p.y;
        }

        // floors
        foreach (Vector2Int p in floorSet)
        {
            GameObject go = Instantiate(floorprefabs, ToWorld(p), Quaternion.identity, tilesHolder.transform);
            go.name = floorprefabs.name;
            floorObjects[p] = go;
            if (++budget % tilesPerFrame == 0) yield return null;
        }

        // walls = every non-floor tile touching a floor (8 neighbours)
        HashSet<Vector2Int> walls = new HashSet<Vector2Int>();
        foreach (Vector2Int f in floorSet)
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    Vector2Int n = new Vector2Int(f.x + dx, f.y + dy);
                    if (!floorSet.Contains(n)) walls.Add(n);
                }

        GameObject doorPrefab = secretDoorPrefab != null ? secretDoorPrefab : wallprefabs;
        foreach (Vector2Int w in walls)
        {
            bool isSecret = secretDoors.Contains(w);
            GameObject prefab = isSecret ? doorPrefab : wallprefabs;
            GameObject go = Instantiate(prefab, ToWorld(w), Quaternion.identity, wallsHolder.transform);
            go.name = prefab.name;
            if (++budget % tilesPerFrame == 0) yield return null;
        }

        // rounded edges
        if (useRoundEdges && roundEdgesWallPrefabs != null)
        {
            foreach (Vector2Int w in walls)
            {
                if (secretDoors.Contains(w)) continue;

                int bit = 0;
                if (!walls.Contains(w + Vector2Int.up)) bit += 1;
                if (!walls.Contains(w + Vector2Int.right)) bit += 2;
                if (!walls.Contains(w + Vector2Int.down)) bit += 4;
                if (!walls.Contains(w + Vector2Int.left)) bit += 8;

                if (bit > 0 && bit < roundEdgesWallPrefabs.Length && roundEdgesWallPrefabs[bit] != null)
                {
                    GameObject go = Instantiate(roundEdgesWallPrefabs[bit], ToWorld(w), Quaternion.identity, wallsHolder.transform);
                    go.name = roundEdgesWallPrefabs[bit].name;
                }
                if (++budget % tilesPerFrame == 0) yield return null;
            }
        }

        // items + enemies on the main map
        int safe2 = enemySafeRadius * enemySafeRadius;
        foreach (Vector2Int p in floorList)
        {
            if (exitTiles.Contains(p)) continue;

            bool top = !floorSet.Contains(p + Vector2Int.up);
            bool right = !floorSet.Contains(p + Vector2Int.right);
            bool bottom = !floorSet.Contains(p + Vector2Int.down);
            bool left = !floorSet.Contains(p + Vector2Int.left);

            TrySpawnItem(p, top, right, bottom, left);
            if (p.sqrMagnitude > safe2) TrySpawnEnemy(p, top, right, bottom, left);
        }

        // hidden chamber content
        foreach (HiddenChamber hc in hiddenChambers)
            SpawnHiddenContent(hc);

        // exits (stairs up / down)
        foreach (PlacedExit e in placedExits)
        {
            GameObject go = Instantiate(e.prefab, ToWorld(e.position), Quaternion.identity, transform);
            go.name = e.hasDirection ? e.prefab.name + "_" + e.direction : e.prefab.name;

            if (e.hasDirection)
            {
                StairExit stair = go.GetComponent<StairExit>();
                if (stair == null) stair = go.AddComponent<StairExit>();
                stair.direction = e.direction;
            }
        }

        Generated = true;
        if (OnDungeonGenerated != null) OnDungeonGenerated();
    }

    void TrySpawnEnemy(Vector2Int p, bool top, bool right, bool bottom, bool left)
    {
        // open ground only (no wall next to it)
        if (top || right || bottom || left) return;
        if (randomEnemiesPrefabs == null || randomEnemiesPrefabs.Length == 0) return;
        if (!Roll(enemySpawnPercent)) return;

        GameObject prefab = randomEnemiesPrefabs[rng.Next(randomEnemiesPrefabs.Length)];
        GameObject go = Instantiate(prefab, ToWorld(p), Quaternion.identity, floorObjects[p].transform);
        go.name = prefab.name;
    }

    void TrySpawnItem(Vector2Int p, bool top, bool right, bool bottom, bool left)
    {
        // next to a wall, but not inside a 1-wide corridor
        bool nearWall = top || right || bottom || left;
        if (!nearWall || (top && bottom) || (right && left)) return;
        if (randomItemsPrefabs == null || randomItemsPrefabs.Length == 0) return;
        if (!Roll(itemSpawnPercent)) return;

        GameObject prefab = randomItemsPrefabs[rng.Next(randomItemsPrefabs.Length)];
        GameObject go = Instantiate(prefab, ToWorld(p), Quaternion.identity, floorObjects[p].transform);
        go.name = prefab.name;
    }

    void SpawnHiddenContent(HiddenChamber hc)
    {
        if (hc.tiles.Count == 0) return;

        if (hiddenLootPrefabs != null && hiddenLootPrefabs.Length > 0)
        {
            for (int i = 0; i < lootPerHiddenChamber; i++)
            {
                // first loot sits in the middle, the rest are scattered
                Vector2Int p = (i == 0 && floorSet.Contains(hc.center)) ? hc.center : hc.tiles[rng.Next(hc.tiles.Count)];
                GameObject prefab = hiddenLootPrefabs[rng.Next(hiddenLootPrefabs.Length)];
                GameObject go = Instantiate(prefab, ToWorld(p), Quaternion.identity, itemsHolder.transform);
                go.name = prefab.name;
            }
        }

        if (randomEnemiesPrefabs != null && randomEnemiesPrefabs.Length > 0)
        {
            for (int i = 0; i < guardsPerHiddenChamber; i++)
            {
                Vector2Int p = hc.tiles[rng.Next(hc.tiles.Count)];
                GameObject prefab = randomEnemiesPrefabs[rng.Next(randomEnemiesPrefabs.Length)];
                GameObject go = Instantiate(prefab, ToWorld(p), Quaternion.identity, floorObjects[p].transform);
                go.name = prefab.name;
            }
        }
    }

    // ------------------------------------------------------------------ DEBUG

    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying) return;

        Gizmos.color = new Color(1f, 0f, 1f, 0.35f);
        foreach (HiddenChamber hc in hiddenChambers)
        {
            foreach (Vector2Int t in hc.tiles) Gizmos.DrawCube(ToWorld(t), Vector3.one * 0.9f);
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireCube(ToWorld(hc.secretDoor), Vector3.one);
            Gizmos.color = new Color(1f, 0f, 1f, 0.35f);
        }

        foreach (PlacedExit e in placedExits)
        {
            Gizmos.color = e.direction == ExitDirection.Down ? Color.green : Color.cyan;
            Gizmos.DrawWireCube(ToWorld(e.position), Vector3.one);
        }
    }
}