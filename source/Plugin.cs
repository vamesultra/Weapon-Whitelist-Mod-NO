// Weapon Whitelist for Nuclear Option
// Adds weapons you choose to specific pylons on specific aircraft.
// Single player only: every addition is removed as soon as you leave single player.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace WeaponWhitelist
{
    public class Rule
    {
        public string aircraft;          // aircraft jsonKey
        public string aircraftName;      // for readability only
        public int hardpoint;            // hardpoint set index
        public string hardpointName;     // used to re-find the pylon if the game reorders them
        public List<string> weapons = new List<string>(); // weapon mount jsonKeys
    }

    public class RuleFile
    {
        public int version = 1;
        public List<Rule> rules = new List<Rule>();
    }

    [BepInPlugin(Guid, "Weapon Whitelist", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "weaponwhitelist";
        public const string Version = "1.0.3";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        private ConfigEntry<KeyboardShortcut> _toggleKey;
        private ConfigEntry<bool> _showMenuButton;
        private string _rulesPath;
        private RuleFile _file = new RuleFile();

        // Every (list, mount) pair this mod added, so it can all be taken back out.
        private readonly List<KeyValuePair<List<WeaponMount>, WeaponMount>> _added =
            new List<KeyValuePair<List<WeaponMount>, WeaponMount>>();

        // Hardpoint sets of hangar preview aircraft seen this session (copies of the prefab's sets).
        private readonly Dictionary<HardpointSet, KeyValuePair<string, int>> _liveSets =
            new Dictionary<HardpointSet, KeyValuePair<string, int>>();

        private bool _applied;

        internal static bool IsSinglePlayer => GameManager.gameState == GameState.SinglePlayer;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Log.LogInfo("Weapon Whitelist starting...");
            _toggleKey = Config.Bind("General", "Open window", new KeyboardShortcut(KeyCode.F11),
                "Key that opens and closes the Weapon Whitelist window.");
            _showMenuButton = Config.Bind("General", "Show main menu button", true,
                "Show a Weapon Whitelist button in the corner of the main menu.");
            _rulesPath = Path.Combine(Paths.ConfigPath, "WeaponWhitelist.rules.json");
            LoadRules();
            new Harmony(Guid).PatchAll(typeof(Patches));
            Log.LogInfo($"Weapon Whitelist {Version} loaded with {_file.rules.Count} pylon rule(s). Active in single player only.");
        }

        // ------------------------------------------------------------------ rules file

        private void LoadRules()
        {
            try
            {
                if (File.Exists(_rulesPath))
                    _file = JsonConvert.DeserializeObject<RuleFile>(File.ReadAllText(_rulesPath)) ?? new RuleFile();
            }
            catch (Exception e)
            {
                Log.LogError($"Could not read {_rulesPath}: {e.Message}. Starting with no rules (the file was not changed).");
                _file = new RuleFile();
                _readOnlyBecauseBroken = true;
            }
            if (_file.rules == null) _file.rules = new List<Rule>();
            foreach (var r in _file.rules) if (r.weapons == null) r.weapons = new List<string>();
        }

        private bool _readOnlyBecauseBroken;

        private void SaveRules()
        {
            if (_readOnlyBecauseBroken)
            {
                _status = "Rules file could not be read at startup, so it was not overwritten. Fix or delete it, then restart.";
                return;
            }
            try
            {
                _file.rules.RemoveAll(r => r.weapons.Count == 0);
                File.WriteAllText(_rulesPath, JsonConvert.SerializeObject(_file, Formatting.Indented));
                _status = "Saved.";
            }
            catch (Exception e)
            {
                _status = "Save failed: " + e.Message;
                Log.LogError(_status);
            }
        }

        private Rule FindRule(string aircraftKey, int hardpoint) =>
            _file.rules.FirstOrDefault(r => r.aircraft == aircraftKey && r.hardpoint == hardpoint);

        private Rule GetOrCreateRule(AircraftDefinition def, HardpointSet[] sets, int index)
        {
            Rule r = FindRule(def.jsonKey, index);
            if (r == null)
            {
                r = new Rule
                {
                    aircraft = def.jsonKey,
                    aircraftName = def.unitName,
                    hardpoint = index,
                    hardpointName = sets[index].name,
                };
                _file.rules.Add(r);
            }
            return r;
        }

        // ------------------------------------------------------------------ applying

        internal void OnGameStateChanged()
        {
            if (IsSinglePlayer) Apply();
            else
            {
                Revert();
                _liveSets.Clear();
            }
        }

        private static HardpointSet[] GetSets(AircraftDefinition def)
        {
            if (def == null || def.unitPrefab == null) return null;
            Aircraft a = def.unitPrefab.GetComponent<Aircraft>();
            return a != null && a.weaponManager != null ? a.weaponManager.hardpointSets : null;
        }

        // Finds the pylon a rule points at, re-finding it by name if the game moved it.
        private static int ResolveIndex(Rule r, HardpointSet[] sets)
        {
            if (sets == null) return -1;
            bool inRange = r.hardpoint >= 0 && r.hardpoint < sets.Length;
            if (inRange && (string.IsNullOrEmpty(r.hardpointName) || sets[r.hardpoint]?.name == r.hardpointName))
                return r.hardpoint;
            for (int i = 0; i < sets.Length; i++)
                if (sets[i] != null && sets[i].name == r.hardpointName) return i;
            return inRange ? r.hardpoint : -1;
        }

        private IEnumerable<WeaponMount> MountsFor(string aircraftKey, int index, HardpointSet[] sets)
        {
            if (Encyclopedia.WeaponLookup == null) yield break;
            foreach (Rule r in _file.rules)
            {
                if (r.aircraft != aircraftKey || ResolveIndex(r, sets) != index) continue;
                foreach (string key in r.weapons)
                {
                    if (key != null && Encyclopedia.WeaponLookup.TryGetValue(key, out WeaponMount m) && m != null && !m.Cargo)
                        yield return m;
                }
            }
        }

        private void AddTo(List<WeaponMount> list, IEnumerable<WeaponMount> mounts)
        {
            if (list == null) return;
            foreach (WeaponMount m in mounts)
            {
                if (list.Contains(m)) continue;
                list.Add(m);
                _added.Add(new KeyValuePair<List<WeaponMount>, WeaponMount>(list, m));
            }
        }

        internal void Apply()
        {
            Revert();
            if (!IsSinglePlayer || Encyclopedia.Lookup == null) return;

            int count = 0;
            foreach (Rule r in _file.rules)
            {
                if (r.weapons.Count == 0) continue;
                if (!Encyclopedia.Lookup.TryGetValue(r.aircraft ?? "", out UnitDefinition ud) || !(ud is AircraftDefinition def))
                {
                    Log.LogWarning($"Rule skipped: aircraft '{r.aircraftName ?? r.aircraft}' is not installed.");
                    continue;
                }
                HardpointSet[] sets = GetSets(def);
                int idx = ResolveIndex(r, sets);
                if (idx < 0)
                {
                    Log.LogWarning($"Rule skipped: pylon '{r.hardpointName}' not found on {def.unitName}.");
                    continue;
                }
                int before = _added.Count;
                AddTo(sets[idx].weaponOptions, MountsFor(def.jsonKey, idx, sets));
                count += _added.Count - before;
            }

            foreach (var live in _liveSets)
            {
                if (!Encyclopedia.Lookup.TryGetValue(live.Value.Key, out UnitDefinition ud) || !(ud is AircraftDefinition def)) continue;
                AddTo(live.Key.weaponOptions, MountsFor(def.jsonKey, live.Value.Value, GetSets(def)));
            }

            _applied = true;
            Log.LogInfo($"Single player: added {count} weapon option(s) to pylons.");
        }

        internal void Revert()
        {
            if (!_applied && _added.Count == 0) return;
            foreach (var pair in _added) pair.Key?.Remove(pair.Value);
            if (_added.Count > 0) Log.LogInfo($"Removed {_added.Count} added weapon option(s).");
            _added.Clear();
            _applied = false;
        }

        // Called before the hangar builds each pylon dropdown for the preview aircraft.
        internal void OnHangarPylon(Aircraft aircraft, HardpointSet set)
        {
            if (!IsSinglePlayer || aircraft == null || set == null || aircraft.weaponManager == null) return;
            AircraftDefinition def = aircraft.definition;
            if (def == null) return;
            int idx = Array.IndexOf(aircraft.weaponManager.hardpointSets, set);
            if (idx < 0) return;
            _liveSets[set] = new KeyValuePair<string, int>(def.jsonKey, idx);
            AddTo(set.weaponOptions, MountsFor(def.jsonKey, idx, GetSets(def)));
        }

        // ------------------------------------------------------------------ window

        private bool _open;
        private Rect _rect = new Rect(80, 80, 980, 600);
        private string _status = "";
        private string _aircraftSearch = "";
        private string _weaponSearch = "";
        private bool _mirror = true;
        private AircraftDefinition _aircraft;
        private int _pylon = -1;
        private Vector2 _scrollA, _scrollP, _scrollW, _scrollAdded;
        private List<AircraftDefinition> _aircraftList;
        private List<WeaponMount> _weaponList;

        private void Update()
        {
            if (_toggleKey.Value.IsDown()) Toggle();
            if (_open && GameManager.gameState.IsSingleOrMultiplayer())
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        private void Toggle()
        {
            _open = !_open;
            if (_open) RefreshLists();
        }

        private void RefreshLists()
        {
            if (Encyclopedia.Lookup == null || Encyclopedia.WeaponLookup == null)
            {
                _aircraftList = null;
                _weaponList = null;
                return;
            }
            _aircraftList = Encyclopedia.Lookup.Values.OfType<AircraftDefinition>()
                .Where(a => a != null && GetSets(a) != null && GetSets(a).Length > 0)
                .Distinct()
                .OrderBy(a => a.unitName)
                .ToList();
            _weaponList = Encyclopedia.WeaponLookup.Values
                .Where(m => m != null && !m.Cargo)
                .Distinct()
                .OrderBy(m => m.mountName ?? m.name)
                .ToList();
        }

        private void OnGUI()
        {
            if (!_open)
            {
                if (_showMenuButton.Value && GameManager.gameState == GameState.Menu &&
                    GUI.Button(new Rect(Screen.width - 190, 10, 180, 28), $"Weapon Whitelist ({_toggleKey.Value})"))
                    Toggle();
                return;
            }
            _rect = GUILayout.Window(0x5757_4C31, _rect, DrawWindow, "Weapon Whitelist  (single player only)");
        }

        private static string PylonName(HardpointSet s, int i) =>
            string.IsNullOrEmpty(s?.name) ? $"Hardpoint {i + 1}" : s.name;

        private static string WeaponName(WeaponMount m) => string.IsNullOrEmpty(m.mountName) ? m.name : m.mountName;

        // Internal = carried in a weapons bay or built into the airframe (internal guns).
        private static bool IsInternal(WeaponMount m)
        {
            if (m.missileBay) return true;
            string text = ((m.jsonKey ?? "") + " " + (m.name ?? "") + " " + (m.mountName ?? "")).ToLowerInvariant();
            return text.Contains("internal") || text.Contains("bay");
        }

        private static string Labelled(WeaponMount m) => WeaponName(m) + (IsInternal(m) ? "  (internal)" : "  (external)");

        private static int MirrorOf(HardpointSet[] sets, int i)
        {
            if (sets == null || i < 0 || i >= sets.Length) return -1;
            if (sets[i].SymmetryWithPrev && i > 0) return i - 1;
            if (i + 1 < sets.Length && sets[i + 1].SymmetryWithPrev) return i + 1;
            return -1;
        }

        private void DrawWindow(int id)
        {
            if (_aircraftList == null) RefreshLists();

            GUILayout.BeginHorizontal();
            GUILayout.Label(IsSinglePlayer
                ? "Status: ACTIVE (single player)"
                : "Status: inactive. Rules only take effect in single player; you can still edit them here.");
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", GUILayout.Width(80))) _open = false;
            GUILayout.EndHorizontal();

            if (_aircraftList == null)
            {
                GUILayout.Label("The game hasn't finished loading its aircraft list yet. Try again in a moment.");
                if (GUILayout.Button("Retry")) RefreshLists();
                GUI.DragWindow();
                return;
            }

            GUILayout.BeginHorizontal();

            // 1. Aircraft
            GUILayout.BeginVertical(GUILayout.Width(230));
            GUILayout.Label("1. Aircraft");
            _aircraftSearch = GUILayout.TextField(_aircraftSearch);
            _scrollA = GUILayout.BeginScrollView(_scrollA, GUILayout.Height(470));
            foreach (AircraftDefinition a in _aircraftList)
            {
                if (_aircraftSearch.Length > 0 &&
                    (a.unitName ?? "").IndexOf(_aircraftSearch, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (a.jsonKey ?? "").IndexOf(_aircraftSearch, StringComparison.OrdinalIgnoreCase) < 0) continue;
                int n = _file.rules.Where(r => r.aircraft == a.jsonKey).Sum(r => r.weapons.Count);
                string label = n > 0 ? $"{a.unitName}  (+{n})" : a.unitName;
                if (GUILayout.Toggle(_aircraft == a, label, "Button") && _aircraft != a)
                {
                    _aircraft = a;
                    _pylon = -1;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            // 2. Pylons
            GUILayout.BeginVertical(GUILayout.Width(250));
            GUILayout.Label("2. Pylon");
            HardpointSet[] sets = GetSets(_aircraft);
            _scrollP = GUILayout.BeginScrollView(_scrollP, GUILayout.Height(495));
            if (sets == null) GUILayout.Label("Pick an aircraft.");
            else
            {
                for (int i = 0; i < sets.Length; i++)
                {
                    if (sets[i] == null) continue;
                    Rule r = FindRule(_aircraft.jsonKey, i);
                    int n = r?.weapons.Count ?? 0;
                    string label = $"{i + 1}. {PylonName(sets[i], i)}" + (n > 0 ? $"  (+{n})" : "");
                    if (GUILayout.Toggle(_pylon == i, label, "Button")) _pylon = i;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            // 3. Weapons
            GUILayout.BeginVertical();
            if (sets == null || _pylon < 0 || _pylon >= sets.Length)
            {
                GUILayout.Label("3. Weapons");
                GUILayout.Label("Pick a pylon.");
            }
            else
            {
                DrawWeapons(sets);
            }
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();

            GUILayout.Label(_status);
            GUI.DragWindow();
        }

        private void DrawWeapons(HardpointSet[] sets)
        {
            HardpointSet set = sets[_pylon];
            int mirror = MirrorOf(sets, _pylon);
            GUILayout.Label($"3. Weapons for {_aircraft.unitName}: {PylonName(set, _pylon)}");

            Rule rule = FindRule(_aircraft.jsonKey, _pylon);
            GUILayout.Label("Added by you:");
            _scrollAdded = GUILayout.BeginScrollView(_scrollAdded, GUILayout.Height(130));
            if (rule == null || rule.weapons.Count == 0) GUILayout.Label("  nothing yet");
            else
            {
                foreach (string key in rule.weapons.ToList())
                {
                    string name = Encyclopedia.WeaponLookup.TryGetValue(key, out WeaponMount m) && m != null
                        ? Labelled(m) : key + " (not installed)";
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(name);
                    if (GUILayout.Button("Remove", GUILayout.Width(70)))
                    {
                        rule.weapons.Remove(key);
                        if (_mirror && mirror >= 0) FindRule(_aircraft.jsonKey, mirror)?.weapons.Remove(key);
                        Changed();
                    }
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndScrollView();

            if (mirror >= 0)
                _mirror = GUILayout.Toggle(_mirror, $" Also apply to the matching pylon ({PylonName(sets[mirror], mirror)})");

            GUILayout.Label("Search for a weapon to add:");
            _weaponSearch = GUILayout.TextField(_weaponSearch);
            _scrollW = GUILayout.BeginScrollView(_scrollW, GUILayout.Height(240));
            int shown = 0;
            foreach (WeaponMount m in _weaponList)
            {
                string name = WeaponName(m);
                if (_weaponSearch.Length > 0 &&
                    name.IndexOf(_weaponSearch, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (m.jsonKey ?? "").IndexOf(_weaponSearch, StringComparison.OrdinalIgnoreCase) < 0) continue;

                bool vanilla = set.weaponOptions.Contains(m) && !IsAddedByMod(set.weaponOptions, m);
                bool already = rule != null && rule.weapons.Contains(m.jsonKey);

                GUILayout.BeginHorizontal();
                GUILayout.Label(Labelled(m));
                GUI.enabled = !vanilla && !already;
                string btn = vanilla ? "Already allowed" : already ? "Added" : "Add";
                if (GUILayout.Button(btn, GUILayout.Width(110)))
                {
                    GetOrCreateRule(_aircraft, sets, _pylon).weapons.Add(m.jsonKey);
                    if (_mirror && mirror >= 0)
                    {
                        Rule mr = GetOrCreateRule(_aircraft, sets, mirror);
                        if (!mr.weapons.Contains(m.jsonKey) && !sets[mirror].weaponOptions.Contains(m)) mr.weapons.Add(m.jsonKey);
                    }
                    Changed();
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                if (++shown >= 150)
                {
                    GUILayout.Label("More results hidden. Type more of the name to narrow it down.");
                    break;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.Label("Changes show in the hangar the next time you pick this aircraft.");
        }

        private bool IsAddedByMod(List<WeaponMount> list, WeaponMount m) =>
            _added.Any(p => ReferenceEquals(p.Key, list) && p.Value == m);

        private void Changed()
        {
            SaveRules();
            if (IsSinglePlayer) Apply();
        }
    }

    internal static class Patches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.SetGameState))]
        private static void AfterSetGameState()
        {
            try { Plugin.Instance?.OnGameStateChanged(); }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponSelector), nameof(WeaponSelector.Initialize),
            new[] { typeof(Aircraft), typeof(HardpointSet), typeof(FactionHQ), typeof(Airbase) })]
        private static void BeforeHangarPylon(Aircraft aircraft, HardpointSet hardpointSet)
        {
            try { Plugin.Instance?.OnHangarPylon(aircraft, hardpointSet); }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }
    }
}
