// ---------------------------------------------------------------
//  Quest Item ESP
//
//  ORIGIN (13.09.2026): the original source was lost in the
//  switch to CachyOS. Restored by
//  DECOMPILING the running QuestItemESP.dll (2.0.0).
// ---------------------------------------------------------------
using BepInEx.Unity.IL2CPP.Configuration;
using BepInEx.Unity.IL2CPP;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.Interactive;
using EFT.Quests;
using SPTushonka.Reflection.Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
namespace QuestItemESP
{
	[BepInPlugin("com.kaan.questitemesp", "Quest Item ESP", "3.0.0")]
	public partial class QuestItemEspPlugin : BasePlugin
	{
		private enum MarkerKind
		{
			QuestFlagged,
			QuestRequired,
			SpaeterNoetig,
			Zone,
			SchluesselFehlt,
			SchluesselDa,
			// From here on the target kinds that all used to go into one
			// pot as "zone". Each now has its own symbol and its
			// own color - you see at a glance what there is to do.
			Ablegen,
			Peilsender,
			Leuchtkugel,
			Ausgang,
			Fluchtpunkt,
			// An item that an active quest wants placed NOW in raid
			// - own color, because it is needed right away.
			Mitbringen
		}

		private struct Marker
		{
			public float Hoehe;

			public string Label;

			public Vector3 Position;

			public float Distance;

			public MarkerKind Kind;

			// Only set for extraction points and quest-related extracts:
			// open, countdown running or not yet unlocked.
			public Ausgangszustand Zustand;

			// The untranslated name of the extract. The extract pass
			// uses it to find again the marker that a quest has already
			// placed.
			public string AusgangsName;
		}

		/// <summary>A zone target: what the quest sends you there for and what
		/// the quest is called.</summary>
		private struct Zonenziel
		{
			public string Quest;

			public MarkerKind Art;
		}

		public const string PluginGuid = "com.kaan.questitemesp";

		internal static new ManualLogSource Log;

		private ConfigEntry<bool> _enabled;

		private ConfigEntry<KeyboardShortcut> _toggleKey;

		private ConfigEntry<float> _maxDistance;

		private ConfigEntry<float> _refreshInterval;

		private ConfigEntry<bool> _showQuestFlagged;

		private ConfigEntry<bool> _showQuestRequired;

		private ConfigEntry<bool> _showZones;

		private ConfigEntry<bool> _showDistance;

		private ConfigEntry<bool> _inBehaeltern;

		private ConfigEntry<bool> _nurBenoetigte;

		private ConfigEntry<bool> _auchSpaetere;

		private ConfigEntry<Color> _colorSpaeter;

		private ConfigEntry<string> _spaeterZusatz;

		private ConfigEntry<bool> _bedarfAnzeigen;

		private ConfigEntry<bool> _schluessel;

		private ConfigEntry<bool> _nurFehlendeSchluessel;

		private ConfigEntry<Color> _colorSchluesselFehlt;

		private ConfigEntry<Color> _colorSchluesselDa;

		private ConfigEntry<int> _maxLabels;

		private ConfigEntry<bool> _objektmitte;

		private ConfigEntry<bool> _showQuestName;

		private ConfigEntry<bool> _showThroughWalls;

		private ConfigEntry<int> _fontSize;

		private ConfigEntry<Color> _colorFlagged;

		private ConfigEntry<Color> _colorRequired;

		private ConfigEntry<Color> _colorZone;

		private ConfigEntry<bool> _debugLog;

		private ConfigEntry<bool> _ausgaenge;

		private ConfigEntry<bool> _zonenOhneGrenze;

		private ConfigEntry<bool> _gegenstaendeOhneGrenze;

		private ConfigEntry<bool> _ausgaengeOhneGrenze;

		private ConfigEntry<bool> _zonenEinfarbig;

		private ConfigEntry<bool> _nurAusAufgaben;

		private ConfigEntry<Color> _colorAblegen;

		private ConfigEntry<Color> _colorPeilsender;

		private ConfigEntry<Color> _colorLeuchtkugel;

		private ConfigEntry<Color> _colorAusgangOffen;

		private ConfigEntry<Color> _colorAusgangCountdown;

		private ConfigEntry<Color> _colorAusgangGesperrt;

		private ConfigEntry<bool> _symboleZeigen;

		private ConfigEntry<bool> _nurImEinsatzbild;

		private ConfigEntry<bool> _beiOptikAus;

		private ConfigEntry<bool> _mitbringenZeigen;

		private ConfigEntry<Color> _colorMitbringen;

		private readonly List<Marker> _markers = new List<Marker>(64);

		private readonly Dictionary<string, string> _wantedItems = new Dictionary<string, string>();

		// Template -> per active quest (ID) the remainder the game keeps
		// for the open condition. From this - not from the
		// total - "noch N" for required items is derived.
		private readonly Dictionary<string, Dictionary<string, Checkmarks.Restposten>> _restBedarf =
			new Dictionary<string, Dictionary<string, Checkmarks.Restposten>>(StringComparer.Ordinal);

		private readonly Dictionary<string, Zonenziel> _wantedZones = new Dictionary<string, Zonenziel>();

		// Extracts a quest requires: extract name -> quest.
		private readonly Dictionary<string, string> _wantedExits =
			new Dictionary<string, string>(StringComparer.Ordinal);

		private bool _ausgaengeGemeldet;

		private TriggerWithId[] _triggerCache = new TriggerWithId[0];

		private float _nextWorldRefresh;

		private float _nextQuestRefresh;

		private float _nextTriggerRefresh;

		// How often the trigger search may still run. The zones are fixed
		// in the level - once at start and once later to be safe
		// (in case part of the map was loaded late) is enough.
		private int _triggerSuchenUebrig = 2;

		// CANDIDATES: the loot list of a map has over 4000 entries on Streets
		// with more loot, of which a handful are wanted.
		// Previously every search run went over all of them. Now the
		// list is searched completely ONCE (full search), and only what
		// had a hit there ends up here. The regular runs
		// only recheck these few entries.
		private readonly List<IKillable> _kandidaten = new List<IKillable>();

		// All entries of the loot list that have already been checked. If something
		// is added (new body, thrown-away item), only the
		// new one is checked; if something disappears, it drops out of the candidates.
		private HashSet<IKillable> _bekannt = new HashSet<IKillable>();

		private Il2CppSystem.Collections.Generic.List<IKillable> _lootListeBeiSuche;

		private int _lootAnzahlBeiSuche = -1;

		private string _zielStand = "";

		private bool _vollsucheNoetig = true;

		private float _naechsteVollsuche;

		// Safety net for what the loot list doesn't report: a bot
		// puts something into a crate, a quest is completed in raid.
		private const float VollsucheSpaetestens = 60f;

		private GUIStyle _style;

		private Texture2D _dot;

		public override void Load()
		{
			Log = base.Log;
			_enabled = base.Config.Bind("1. General", "Enabled", defaultValue: true, "Show markers.");
			_toggleKey = base.Config.Bind("1. General", "Toggle key", new KeyboardShortcut(KeyCode.F8), "Shows and hides the markers. F9 is used by the PAUSE mod.");
			_maxDistance = base.Config.Bind("1. General", "Max distance", 150f, new ConfigDescription("Only targets within this distance (meters).", new AcceptableValueRange<float>(10f, 1000f)));
			_refreshInterval = base.Config.Bind("1. General", "Refresh interval", 0.5f, new ConfigDescription("Seconds between two searches.", new AcceptableValueRange<float>(0.1f, 5f)));
			_showQuestFlagged = base.Config.Bind("2. Categories", "Quest items (flag)", defaultValue: true, "Items with the quest flag set: folders, markers, hard drives, hidden crates.");
			_showQuestRequired = base.Config.Bind("2. Categories", "Items required by quests", defaultValue: true, "Normal items that an active quest asks for (e.g. bronze pocket watch, Salewa).");
			_showZones = base.Config.Bind("2. Categories", "Quest zones", defaultValue: true, "Places to plant, mark or visit.");
			_showDistance = base.Config.Bind("3. Display", "Show distance", defaultValue: true, "");
			_showQuestName = base.Config.Bind("3. Display", "Show quest names", defaultValue: true, "Appends the name of the related quest.");

			_maxLabels = base.Config.Bind("3. Display", "Maximum number of labels", 12,
				new ConfigDescription(
					"Limits how many names are on screen at once - the nearest "
					+ "first. Without a limit, loot areas turn into an "
					+ "unreadable lump. 0 = no limit.",
					new AcceptableValueRange<int>(0, 60)));

			_inBehaeltern = base.Config.Bind("2. Categories", "Also search containers and corpses", defaultValue: true,
				"Also searches crates, jackets, safes and corpses. Without this only "
				+ "loose items are found - if the quest "
				+ "item is inside a jacket, you get no marker at all.");
			_nurBenoetigte = base.Config.Bind("2. Categories", "Show only still needed", defaultValue: true,
				"Uses the calculation of AllQuestsCheckmarks - the same one that shows "
				+ "\"Total needed: 15 FiR\" and \"In Stash: 5\" in the inventory. Once the need "
				+ "is covered, the item is no longer marked. Without that mod "
				+ "nothing changes.");
			_auchSpaetere = base.Config.Bind("2. Categories", "Also for quests not yet accepted", defaultValue: true,
				"AllQuestsCheckmarks also knows what later quests need (in the inventory "
				+ "under \"Future quests\"). When enabled, these items are "
				+ "marked too - you collect them before the quest comes up.");
			_spaeterZusatz = base.Config.Bind("3. Display", "Suffix for later quests", "(later)",
				"Appended to the label if the related quest has not even been\n"
				+ "accepted yet. Otherwise such a find looks just like one for\n"
				+ "an active quest. Leave empty to turn the suffix off - the\n"
				+ "separate color stays anyway.");
			_colorSpaeter = base.Config.Bind("3. Display", "Color later quest", new Color(0.6f, 0.62f, 0.78f, 1f),
				"Item for a quest you have not accepted yet.\n"
				+ "Deliberately muted: it is less urgent than everything else.");
			_bedarfAnzeigen = base.Config.Bind("3. Display", "Remaining amount on label", defaultValue: true,
				"Appends to the label how many are still missing, e.g. \"need 10 FiR\".");
			_objektmitte = base.Config.Bind("3. Display", "Marker on object center", defaultValue: true,
				"On: the marker sits on the visible center of the item, as in Sense.\n"
				+ "Off: it sits on the model's origin point plus 15 cm - depending on the\n"
				+ "model that is at the bottom or at a corner.");
			WeltmarkenEinstellungenAnlegen();
			_showThroughWalls = base.Config.Bind("3. Display", "Show through walls", defaultValue: true, "Off: markers are hidden when geometry is in between.");
			_fontSize = base.Config.Bind("3. Display", "Font size", 14, new ConfigDescription("", new AcceptableValueRange<int>(1, 40)));
			_colorFlagged = base.Config.Bind("3. Display", "Color quest items", new Color(0.75f, 0f, 1f, 1f), "");
			_colorRequired = base.Config.Bind("3. Display", "Color required items", new Color(1f, 0.75f, 0f, 1f), "");
			_colorZone = base.Config.Bind("3. Display", "Color zones", new Color(0f, 0.85f, 1f, 1f), "");
			_schluessel = base.Config.Bind("2. Categories", "Keys and keycards", defaultValue: true,
				"Marks every key and keycard in the raid - including those "
				+ "that belong to no quest.");
			_nurFehlendeSchluessel = base.Config.Bind("2. Categories", "Only missing keys", defaultValue: false,
				"When enabled, keys already in the stash are not shown "
				+ "at all - instead of being marked white.");
			_colorSchluesselFehlt = base.Config.Bind("3. Display", "Color key - missing", new Color(0.75f, 0.3f, 1f, 1f),
				"Key you do not own yet.");
			_colorSchluesselDa = base.Config.Bind("3. Display", "Color key - owned", new Color(0.2f, 1f, 0.35f, 1f),
				"Key of which at least one is already in the stash.");
			_nurAusAufgaben = base.Config.Bind("2. Categories", "Only items of active quests", defaultValue: true,
				"A quest item ALWAYS carries its flag - even if the\n"
				+ "related quest is done or you never accepted it. Such\n"
				+ "items lie in the world but cannot be picked up.\n"
				+ "On: only mark what an ACTIVE quest asks for (Dynamic Maps\n"
				+ "does the same).\n"
				+ "Off: mark every flagged item, as before.");
			_zonenOhneGrenze = base.Config.Bind("2. Categories", "Zones without distance limit", defaultValue: true,
				"Quest zones are ALWAYS shown, no matter how far away. They are the\n"
				+ "signposts to the objective - a zone that only appears when you are\n"
				+ "almost standing in it does not help you find it. Applies to zones only;\n"
				+ "items stay bound to 'Max distance'.");
			_gegenstaendeOhneGrenze = base.Config.Bind("2. Categories", "Quest items without distance limit", defaultValue: true,
				"Real quest items (quest items, purple - e.g. documents,\n"
				+ "USB sticks) are ALWAYS shown like quest zones, no matter how far away.\n"
				+ "Normal hand-in items (yellow, 'need x FiR'), keys and\n"
				+ "everything else stay bound to 'Max distance'.");
			_ausgaengeOhneGrenze = base.Config.Bind("2. Categories", "Extracts without distance limit", defaultValue: true,
				"Your own extracts are ALWAYS shown, no matter how far away.\n"
				+ "An extract is a destination you want to walk to - it has to be\n"
				+ "visible from 300 m too. Off: extracts only within\n"
				+ "'Max distance', as before.");
			_zonenEinfarbig = base.Config.Bind("3. Display", "All zone types in the zone color", defaultValue: true,
				"On: every location objective - go there, place, beacon, flare -\n"
				+ "gets the color set under 'Color zones'. The SYMBOLS still\n"
				+ "tell the types apart.\n"
				+ "Off: every type has its own color.");
			_ausgaenge = base.Config.Bind("2. Categories", "My extracts", defaultValue: true,
				"Shows the extraction points THIS raid gives you - the same list "
				+ "the game shows on the extract display.");
			// The colors are those of the QuestMarkers mod, so that the symbols look
			// as intended there.
			_colorAblegen = base.Config.Bind("3. Display", "Color place", new Color(0.525f, 0.725f, 0.416f, 1f),
				"Places where something is to be placed or marked.");
			_colorPeilsender = base.Config.Bind("3. Display", "Color beacon", new Color(0.714f, 0.6f, 0.878f, 1f), "");
			_colorLeuchtkugel = base.Config.Bind("3. Display", "Color flare", new Color(0.878f, 0.639f, 0.361f, 1f), "");
			_mitbringenZeigen = base.Config.Bind("2. Categories", "Highlight items to bring", defaultValue: true,
				"If an active quest wants an item placed somewhere\n"
				+ "(propane tank, marker, camera ...), it is marked until you\n"
				+ "CARRY enough of it - no matter how many are in the hideout.\n"
				+ "Off: such items go through the normal requirement calculation,\n"
				+ "which counts the hideout stash.");
			_colorMitbringen = base.Config.Bind("3. Display", "Color bring", new Color(1f, 0.35f, 0.35f, 1f),
				"Items you need for a quest NOW in the raid.");
			_colorAusgangOffen = base.Config.Bind("3. Display", "Color extract - open", new Color(0.42f, 0.85f, 0.45f, 1f), "");
			_colorAusgangCountdown = base.Config.Bind("3. Display", "Color extract - countdown running", new Color(0.95f, 0.72f, 0.3f, 1f), "");
			_colorAusgangGesperrt = base.Config.Bind("3. Display", "Color extract - unconfirmed", new Color(0.65f, 0.67f, 0.7f, 1f),
				"Also for extracts whose availability is rolled - "
				+ "the color deliberately does NOT reveal the roll.");
			_symboleZeigen = base.Config.Bind("3. Display", "Symbols instead of dots", defaultValue: true,
				"A separate symbol per target type. Needs a shader that supports textures - "
				+ "if that does not work, the dot stays (noted in the log).");
			_nurImEinsatzbild = base.Config.Bind("3. Display", "Only in raid view", defaultValue: true,
				"No markers in the inventory, after death or in spectator view.");
			_beiOptikAus = base.Config.Bind("3. Display", "Hide while aiming through optics", defaultValue: true,
				"A magnifying sight renders with its own camera - the markers "
				+ "would be in the wrong place in the lens image.");
			_debugLog = base.Config.Bind("9. Debug", "Verbose log", defaultValue: false, "Writes detected quests, items and zones to the BepInEx log.");
			SettingsMigration.Run(Config, Log,
				("4. Weltmarken", "Marken nachzeichnen", _nachzeichnen),
				("1. Allgemein", "Aktiviert", _enabled),
				("1. Allgemein", "Umschalttaste", _toggleKey),
				("1. Allgemein", "Maximale Entfernung", _maxDistance),
				("1. Allgemein", "Aktualisierungsintervall", _refreshInterval),
				("2. Kategorien", "Quest-Items (Flag)", _showQuestFlagged),
				("2. Kategorien", "Von Quests verlangte Items", _showQuestRequired),
				("2. Kategorien", "Quest-Zonen", _showZones),
				("3. Darstellung", "Entfernung anzeigen", _showDistance),
				("3. Darstellung", "Questnamen anzeigen", _showQuestName),
				("3. Darstellung", "Hoechstens x Beschriftungen", _maxLabels),
				("2. Kategorien", "Auch in Behaeltern und Leichen suchen", _inBehaeltern),
				("2. Kategorien", "Nur noch benoetigte anzeigen", _nurBenoetigte),
				("2. Kategorien", "Auch fuer noch nicht angenommene Aufgaben", _auchSpaetere),
				("3. Darstellung", "Zusatz bei spaeteren Aufgaben", _spaeterZusatz),
				("3. Darstellung", "Farbe spaetere Aufgabe", _colorSpaeter),
				("3. Darstellung", "Offene Menge am Etikett", _bedarfAnzeigen),
				("3. Darstellung", "Marke auf die Objektmitte", _objektmitte),
				("3. Darstellung", "Durch Waende anzeigen", _showThroughWalls),
				("3. Darstellung", "Schriftgroesse", _fontSize),
				("3. Darstellung", "Farbe Quest-Items", _colorFlagged),
				("3. Darstellung", "Farbe verlangte Items", _colorRequired),
				("3. Darstellung", "Farbe Zonen", _colorZone),
				("2. Kategorien", "Schluessel und Schluesselkarten", _schluessel),
				("2. Kategorien", "Nur fehlende Schluessel", _nurFehlendeSchluessel),
				("3. Darstellung", "Farbe Schluessel - fehlt", _colorSchluesselFehlt),
				("3. Darstellung", "Farbe Schluessel - vorhanden", _colorSchluesselDa),
				("2. Kategorien", "Nur Gegenstaende laufender Aufgaben", _nurAusAufgaben),
				("2. Kategorien", "Zonen ohne Entfernungsgrenze", _zonenOhneGrenze),
				("2. Kategorien", "Aufgaben-Gegenstaende ohne Entfernungsgrenze", _gegenstaendeOhneGrenze),
				("2. Kategorien", "Ausgaenge ohne Entfernungsgrenze", _ausgaengeOhneGrenze),
				("3. Darstellung", "Alle Zonenarten in der Zonenfarbe", _zonenEinfarbig),
				("2. Kategorien", "Meine Ausgaenge", _ausgaenge),
				("3. Darstellung", "Farbe Ablegen", _colorAblegen),
				("3. Darstellung", "Farbe Peilsender", _colorPeilsender),
				("3. Darstellung", "Farbe Leuchtkugel", _colorLeuchtkugel),
				("2. Kategorien", "Mitzubringendes hervorheben", _mitbringenZeigen),
				("3. Darstellung", "Farbe Mitbringen", _colorMitbringen),
				("3. Darstellung", "Farbe Ausgang - offen", _colorAusgangOffen),
				("3. Darstellung", "Farbe Ausgang - Countdown laeuft", _colorAusgangCountdown),
				("3. Darstellung", "Farbe Ausgang - nicht bestaetigt", _colorAusgangGesperrt),
				("3. Darstellung", "Symbole statt Punkte", _symboleZeigen),
				("3. Darstellung", "Nur im Einsatzbild", _nurImEinsatzbild),
				("3. Darstellung", "Beim Zielen durch Optik ausblenden", _beiOptikAus),
				("9. Debug", "Ausfuehrliches Log", _debugLog),
				("3. Darstellung", "Gleiche zusammenfassen", _buendeln),
				("3. Darstellung", "Zusammenfassen bis", _buendelRadius),
				("4. Weltmarken", "Marken als Objekte in der Welt zeichnen", _weltmarken),
				("4. Weltmarken", "Symbolgroesse", _symbolGroesse),
				("4. Weltmarken", "Zeichengroesse", _symbolFaktor),
				("4. Weltmarken", "Groessenbegrenzung", _groessenGrenze),
				("4. Weltmarken", "Groessenbegrenzung fuer Zonen", _zonenGroessenGrenze),
				("4. Weltmarken", "Verbindungslinie", _verbindungslinie),
				("4. Weltmarken", "Schriftgroesse", _textGroesse));
			_fontSize.SettingChanged += delegate
			{
				_style = null;
			};
			// Other categories or limits in the F12 menu -> the candidates
			// from before no longer fit, so search again.
			base.Config.SettingChanged += delegate
			{
				_vollsucheNoetig = true;
			};
			// 5.0: A BasePlugin gets neither Update nor OnGUI - a
			// small Unity object takes care of that.
			QuestItemHost.Plugin = this;
			AddComponent<QuestItemHost>();
			Log.LogInfo("Quest Item ESP v2 loaded.");
		}

		internal void Update()
		{
			if (_toggleKey.Value.IsDown())
			{
				_enabled.Value = !_enabled.Value;
				if (!_enabled.Value)
				{
					_markers.Clear();
					WeltmarkenAbgleichen();
				}
				Log.LogInfo("ESP " + (_enabled.Value ? "ON" : "OFF") + " (key)");
			}
			if (!_enabled.Value)
			{
				return;
			}
			if (!Singleton<GameWorld>.Instantiated)
			{
				if (_markers.Count > 0)
				{
					_markers.Clear();
					WeltmarkenAbgleichen();
				}
				if (_triggerCache.Length != 0)
				{
					_triggerCache = new TriggerWithId[0];
					_levelZonen.Clear();
					// In the next raid re-read immediately, not only
					// after up to 30 seconds.
					_nextTriggerRefresh = 0f;
				}
				_triggerSuchenUebrig = 2;
				if (_lootListeBeiSuche != null)
				{
					KandidatenVergessen();
				}
				return;
			}
			// Dead, in the inventory, in the follow perspective or looking through a
			// scope: draw nothing. The markers are cleared in the
			// process, not just frozen - otherwise they would stay there.
			if (!MarkenErlaubt())
			{
				if (_markers.Count > 0)
				{
					_markers.Clear();
					WeltmarkenAbgleichen();
				}
				return;
			}

			try
			{
				if (Time.time >= _nextQuestRefresh)
				{
					_nextQuestRefresh = Time.time + 5f;
					RefreshQuestTargets();
					// If something changed about the wanted things (quest
					// completed, subgoal done), search again - otherwise not.
					string stand = ZielStand();
					if (stand != _zielStand)
					{
						_zielStand = stand;
						_vollsucheNoetig = true;
					}
				}
				if (_triggerSuchenUebrig > 0 && Time.time >= _nextTriggerRefresh)
				{
					_triggerSuchenUebrig--;
					_nextTriggerRefresh = Time.time + 30f;
					// With "true" also the DISABLED triggers. Many
					// quest zones sit in the level as an inactive object and
					// are only armed when the quest is active - without the
					// flag they were invisible to us.
					_triggerCache = UnityEngine.Object.FindObjectsOfType<TriggerWithId>(includeInactive: true);
					_levelZonen.Clear();
					for (int z = 0; z < _triggerCache.Length; z++)
					{
						if (_triggerCache[z] != null && !string.IsNullOrEmpty(_triggerCache[z].Id))
						{
							_levelZonen.Add(_triggerCache[z].Id);
						}
					}
					if (_debugLog.Value)
					{
						Log.LogInfo("Triggers in level: " + _triggerCache.Length);
					}
				}
				if (Time.time >= _nextWorldRefresh)
				{
					_nextWorldRefresh = Time.time + _refreshInterval.Value;
					RefreshMarkers();
					WeltmarkenAbgleichen();
				}
			}
			catch (Exception ex)
			{
				Log.LogError("Error in Update: " + ex);
				_markers.Clear();
			}
		}

		private void RefreshQuestTargets()
		{
			_wantedItems.Clear();
			_restBedarf.Clear();
			_wantedZones.Clear();
			_wantedExits.Clear();
			_mitbringen.Clear();
			_uebersprungen = 0;
			if (!_showQuestRequired.Value && !_showZones.Value)
			{
				return;
			}
			Player mainPlayer = Singleton<GameWorld>.Instance.MainPlayer;
			if (mainPlayer == null)
			{
				return;
			}
			QuestController value = mainPlayer.QuestController;
			if (value == null)
			{
				if (_debugLog.Value && !_ohneQuestverwaltung)
				{
					_ohneQuestverwaltung = true;
					Log.LogWarning("The player has no quest controller - normal as a Scav.");
				}
				return;
			}
			_ohneQuestverwaltung = false;
			QuestBook buch = value.Quests;
			if (buch == null)
			{
				if (_debugLog.Value)
				{
					Log.LogWarning("No quest collection found in the controller.");
				}
				return;
			}
			int num = 0;
			_aufgabenStand.Clear();
			foreach (Quest item in buch.ToManagedList())
			{
				if (item == null)
				{
					continue;
				}
				// FIRST remember the state of every quest - also the not yet
				// accepted and the completed ones. Only that makes it possible
				// to say later whether an item belongs to something that
				// is still pending at all.
				string kennung = AufgabenKennung(item);
				if (!string.IsNullOrEmpty(kennung))
				{
					_aufgabenStand[kennung] = (int)item.QuestStatus;
				}
				if (!IsStarted(item))
				{
					continue;
				}
				// SPT 5.0 has invisible helper quests without a name ("player has
				// been here"). The game shows them nowhere, so no marker either -
				// it would only carry the bare id.
				if (string.IsNullOrEmpty(item.Template?.Name))
				{
					continue;
				}
				num++;
				string questName = GetQuestName(item);
				foreach (Condition condition in GetConditions(item))
				{
					if (condition == null)
					{
						continue;
					}
					// Skip completed subgoals. Previously ALL
					// conditions of an active quest were taken over - so the
					// marker stayed after the subgoal was already
					// ticked off. Only when the WHOLE quest was done
					// did it disappear. Dynamic Maps checks each condition
					// individually, now we do too.
					if (BedingungErledigt(item, condition))
					{
						_uebersprungen++;
						continue;
					}
					// Subgoals can build on each other: step 2 only
					// becomes visible in game once step 1 is done.
					// Without this check we had marked step 2 from the
					// start - a marker for something that isn't
					// due yet at all.
					if (!BedingungSichtbar(item, condition))
					{
						_uebersprungen++;
						continue;
					}
					ReadCondition(item, condition, questName);
				}
			}
			AmMannZaehlen();
			if (_debugLog.Value)
			{
				Log.LogInfo($"Active quests: {num} | wanted items: {_wantedItems.Count} | zones: {_wantedZones.Count} | completed objectives skipped: {_uebersprungen}");
				// Distribution of quest states - this shows
				// whether the quest book also lists the not yet accepted ones.
				var verteilung = new Dictionary<int, int>();
				foreach (KeyValuePair<string, int> a in _aufgabenStand)
				{
					verteilung.TryGetValue(a.Value, out int n);
					verteilung[a.Value] = n + 1;
				}
				string standText = "";
				foreach (KeyValuePair<int, int> v in verteilung)
				{
					standText += (standText.Length > 0 ? ", " : "") + StandName(v.Key) + "=" + v.Value;
				}
				if (standText != _letzterStandText)
				{
					_letzterStandText = standText;
					Log.LogInfo("Quest book: " + _aufgabenStand.Count + " quests (" + standText + ")");
				}
				// Which quest sends you where? Only on change, otherwise
				// the same list is in the log every five seconds.
				string zonenListe = "";
				foreach (KeyValuePair<string, Zonenziel> z in _wantedZones)
				{
					if (zonenListe.Length > 0)
					{
						zonenListe += " ; ";
					}
					zonenListe += z.Value.Art + " [" + z.Value.Quest + "]";
				}
				if (zonenListe != _letzteZonenListe)
				{
					_letzteZonenListe = zonenListe;
					Log.LogInfo("Zones from: " + ((zonenListe.Length == 0) ? "(none)" : zonenListe));
				}
			}
		}

		private bool _ohneQuestverwaltung;

		private string _letzteZonenListe = "";

		private string _letzterStandText = "";

		private string _letzteZonenMeldung = "";

		private static string StandName(int stand)
		{
			switch (stand)
			{
				case 0: return "locked";
				case 1: return "available";
				case 2: return "accepted";
				case 3: return "ready to turn in";
				case 4: return "turned in";
				case 5: return "failed";
				default: return "Status" + stand;
			}
		}

		private static int _uebersprungen;

		private static bool _erledigtFehlerGemeldet;

		private static bool _sichtbarFehlerGemeldet;

		/// <summary>
		/// True if this subgoal is already ticked off. The quest
		/// itself is then still active, only this one condition isn't.
		/// </summary>
		private static bool BedingungErledigt(Quest quest, Condition condition)
		{
			try
			{
				// The game answers the question itself.
				return quest.IsConditionDone(condition);
			}
			catch (Exception ex)
			{
				if (!_erledigtFehlerGemeldet)
				{
					_erledigtFehlerGemeldet = true;
					Log.LogWarning("Objective check: IsConditionDone failed - " + ex.Message);
				}
				return false;
			}
		}

		/// <summary>Asks the game whether this subgoal is already due.
		/// If the question fails, it counts as visible.</summary>
		private static bool BedingungSichtbar(Quest quest, Condition condition)
		{
			try
			{
				return quest.CheckVisibilityStatus(condition);
			}
			catch (Exception ex)
			{
				if (!_sichtbarFehlerGemeldet)
				{
					_sichtbarFehlerGemeldet = true;
					Log.LogWarning("Visibility check: CheckVisibilityStatus failed - " + ex.Message);
				}
				return true;
			}
		}

		/// <summary>State of every quest in the quest book: ID -> numeric value
		/// of EQuestStatus. 2 means accepted, 4 completed and handed in.</summary>
		private readonly Dictionary<string, int> _aufgabenStand =
			new Dictionary<string, int>(StringComparer.Ordinal);

		/// <summary>The ID of a quest. It is in the template, not
		/// on the quest itself.</summary>
		private static string AufgabenKennung(Quest quest)
		{
			string id = quest.Template?.Id;
			if (id == null)
			{
				id = quest.Id;
			}
			return id;
		}

		/// <summary>Is this quest still pending? Completed and handed-in ones
		/// drop out; a quest the quest book doesn't know at all
		/// counts as future and stays in.</summary>
		private bool AufgabeStehtAus(string kennung)
		{
			if (string.IsNullOrEmpty(kennung))
			{
				return true;
			}
			if (!_aufgabenStand.TryGetValue(kennung, out int stand))
			{
				// Not in the quest book: a quest that is yet to come.
				return true;
			}
			// EQuestStatus: 3 = all conditions met, 4 = handed in,
			// 5 = failed, 7 = marked as failed, 8 = expired.
			// All of these are done as far as we are concerned.
			return stand != 3 && stand != 4 && stand != 5 && stand != 7 && stand != 8;
		}

		private static bool IsStarted(Quest quest)
		{
			return quest.QuestStatus == EQuestStatus.Started;
		}

		private static string GetQuestName(Quest quest)
		{
			string text = quest.Template?.Name;
			if (!string.IsNullOrEmpty(text))
			{
				return text;
			}
			return quest.Id ?? "Quest";
		}

		private static bool _bedingungenFehlerGemeldet;

		private static List<Condition> GetConditions(Quest quest)
		{
			// So far only NecessaryConditions. Dynamic Maps instead takes
			// quest.Template.Conditions[AvailableForFinish] - that contains
			// conditions which may be missing in NecessaryConditions. We
			// now take both.
			List<Condition> alle = new List<Condition>();
			try
			{
				var notwendig = quest.NecessaryConditions;
				if (notwendig != null)
				{
					foreach (Condition c in notwendig.ToManagedList())
					{
						if (c != null)
						{
							alle.Add(c);
						}
					}
				}
			}
			catch (Exception ex)
			{
				MeldeBedingungsFehler("NecessaryConditions", ex);
			}
			VorlagenBedingungen(quest, alle);
			return alle;
		}

		private static void MeldeBedingungsFehler(string quelle, Exception ex)
		{
			if (!_bedingungenFehlerGemeldet)
			{
				_bedingungenFehlerGemeldet = true;
				Log.LogWarning("Conditions not readable (" + quelle + "): " + ex.Message);
			}
		}

		/// <summary>
		/// Reads quest.Template.Conditions and appends everything that is under
		/// the key AvailableForFinish - that is how Dynamic Maps does it.
		/// </summary>
		private static void VorlagenBedingungen(Quest quest, List<Condition> ziel)
		{
			try
			{
				ConditionsDict woerterbuch = quest.Template?.Conditions;
				if (woerterbuch == null
					|| !woerterbuch.TryGetValue(EQuestStatus.AvailableForFinish, out ConditionCollection liste)
					|| liste == null)
				{
					return;
				}
				foreach (Condition c in liste.ToManagedList())
				{
					// NecessaryConditions is in the game only a filter on exactly
					// this list (Quest.Conditions = Template.Conditions) -
					// the same objects. Without this check every
					// necessary condition would arrive twice: the remaining demand
					// doubled, bring-along quantities likewise.
					// 5.0: compare pointers, not the wrappers.
					if (c != null && !ziel.Exists(schon => schon.Pointer == c.Pointer))
					{
						ziel.Add(c);
					}
				}
			}
			catch (Exception ex)
			{
				MeldeBedingungsFehler("Template.Conditions", ex);
			}
		}

		private void ReadCondition(Quest quest, Condition condition, string questName, int tiefe = 0)
		{
			// EFT's condition classes are NOT obfuscated, you may
			// call them by name: the compiler notices a rename
			// immediately, and we learn the KIND of target - placing,
			// beacon, flare are simply not the same as
			// "walk somewhere".
			// 5.0: ConditionZone no longer has a single zoneId but
			// the list zoneIds. The former fallback via field names
			// (zoneId/zoneID/zoneIds/target) is gone - all classes that
			// carry such values are listed below.
			if (_showZones.Value)
			{
				switch (condition)
				{
					case ConditionLeaveItemAtLocation ablegen:
					{
						string[] orte = Texte(ablegen.zoneIds);
						ZonenMerken(orte, questName, MarkerKind.Ablegen);
						// You need to have the item with you IN RAID - remember it.
						MitbringenMerken(Texte(ablegen.target), ablegen.value, questName, orte);
						break;
					}
					case ConditionPlaceBeacon peilsender:
					{
						string[] orte = Texte(peilsender.zoneIds);
						ZonenMerken(orte, questName, MarkerKind.Peilsender);
						MitbringenMerken(Texte(peilsender.target), peilsender.value, questName, orte);
						break;
					}
					case ConditionZone zone:
						ZonenMerken(Texte(zone.zoneIds), questName, MarkerKind.Zone);
						break;
					case ConditionLaunchFlare leuchtkugel:
						ZoneMerken(leuchtkugel.zoneID, questName, MarkerKind.Leuchtkugel);
						break;
					case ConditionVisitPlace besuch:
						ZoneMerken(besuch.target, questName, MarkerKind.Zone);
						break;
					case ConditionInZone inZone:
						ZonenMerken(Texte(inZone.zoneIds), questName, MarkerKind.Zone);
						break;
					case ConditionExitName ausgang:
						if (!string.IsNullOrEmpty(ausgang.exitName))
						{
							_wantedExits[ausgang.exitName] = questName;
						}
						break;
				}
			}
			// Counter conditions ("kill X in zone Y", "scout and observe
			// A, B and C") carry their actual conditions one level deeper.
			//
			// Only the OUTER condition is checked for done/visible
			// (the caller already does that) - the inner ones are NOT. Dynamic Maps
			// does it that way too. Reason: inner conditions are not in the
			// quest's visibility tree. CheckVisibilityStatus reports them
			// as "not visible", and on 21.09.2026 all
			// scouting quests got dropped because of it (Delivery Delay - Part 2).
			if (tiefe < 4 && condition is ConditionCounterCreator zaehler
				&& zaehler._templateConditions?.Conditions is ConditionCollection innen)
			{
				foreach (Condition c in innen.ToManagedList())
				{
					if (c != null && c.Pointer != condition.Pointer)
					{
						ReadCondition(quest, c, questName, tiefe + 1);
					}
				}
			}
			if (!_showQuestRequired.Value || (!(condition is ConditionFindItem) && !(condition is ConditionHandoverItem)))
			{
				return;
			}
			// "Bring 5 items of the category Electronics" - there
			// target contains CATEGORIES, not templates. Whoever doesn't catch that
			// compares category IDs with template IDs: nothing
			// ever matches, and if it does, it is the wrong find.
			if (condition is ConditionFindItem suche && suche.TargetIsCategory)
			{
				if (_debugLog.Value)
				{
					Log.LogInfo("'" + questName + "' searches for a whole category - there is no marker for that.");
				}
				return;
			}
			string[] array = Texte(((ConditionItem)condition).target);
			Checkmarks.Restposten posten = RestAusSpiel(quest, condition, condition is ConditionHandoverItem);
			string aufgabe = AufgabenKennung(quest) ?? questName ?? "";
			for (int i = 0; i < array.Length; i++)
			{
				if (!string.IsNullOrEmpty(array[i]))
				{
					_wantedItems[array[i]] = questName;
					RestMerken(array[i], aufgabe, posten);
				}
			}
		}

		/// <summary>Copies a string list of the game into our own.</summary>
		private static string[] Texte(Il2CppStringArray quelle)
		{
			if (quelle == null)
			{
				return Array.Empty<string>();
			}
			string[] ziel = new string[quelle.Length];
			for (int i = 0; i < ziel.Length; i++)
			{
				ziel[i] = quelle[i];
			}
			return ziel;
		}

		private void ZonenMerken(string[] zonen, string questName, MarkerKind art)
		{
			for (int i = 0; i < zonen.Length; i++)
			{
				ZoneMerken(zonen[i], questName, art);
			}
		}

		/// <summary>What this open condition still requires according to the game:
		/// value minus CurrentValue of its ProgressChecker. If the game hasn't
		/// connected any progress for it, the entry is unknown.</summary>
		private static Checkmarks.Restposten RestAusSpiel(Quest quest, Condition condition, bool abgabe)
		{
			var posten = new Checkmarks.Restposten
			{
				Abgabe = abgabe,
				Fir = condition is ConditionItem gegenstand && gegenstand.onlyFoundInRaid
			};
			try
			{
				var alle = quest.ProgressCheckers;
				if (alle != null
					&& alle.TryGetValue(condition, out ConditionProgressChecker pruefer)
					&& pruefer != null && pruefer.HasGetter())
				{
					posten.Rest = condition.value - pruefer.CurrentValue;
					posten.Bekannt = true;
				}
			}
			catch
			{
				posten.Bekannt = false;
			}
			return posten;
		}

		/// <summary>One entry per quest and template. If a quest requires the
		/// same item to be found AND handed over, only the
		/// hand-over counts - adding both would mean requiring the same pieces
		/// twice.</summary>
		private void RestMerken(string vorlage, string aufgabe, Checkmarks.Restposten neu)
		{
			if (!_restBedarf.TryGetValue(vorlage, out Dictionary<string, Checkmarks.Restposten> jeAufgabe))
			{
				jeAufgabe = new Dictionary<string, Checkmarks.Restposten>(StringComparer.Ordinal);
				_restBedarf[vorlage] = jeAufgabe;
			}
			if (!jeAufgabe.TryGetValue(aufgabe, out Checkmarks.Restposten alt))
			{
				jeAufgabe[aufgabe] = neu;
				return;
			}
			Checkmarks.Restposten ergebnis;
			if (alt.Abgabe != neu.Abgabe)
			{
				// Find + hand over: the hand-over applies, FiR is required by whichever
				// of the two requires it.
				ergebnis = alt.Abgabe ? alt : neu;
				ergebnis.Fir = alt.Fir || neu.Fir;
			}
			else
			{
				// Two conditions of the same kind: both want to be fulfilled.
				ergebnis = alt;
				ergebnis.Rest = Math.Max(0.0, alt.Rest) + Math.Max(0.0, neu.Rest);
				ergebnis.Fir = alt.Fir || neu.Fir;
				ergebnis.Bekannt = alt.Bekannt && neu.Bekannt;
			}
			jeAufgabe[aufgabe] = ergebnis;
		}

		/// <summary>What a quest wants placed in raid.</summary>
		private struct Mitbringziel
		{
			public string Quest;

			// The required quantity per drop location (zone ID). Kept separate
			// because the locations can be on different maps - only
			// what has to be placed on the CURRENT map is counted.
			public List<KeyValuePair<string[], int>> Orte;
		}

		// Zone IDs that exist on the current map - from the same
		// triggers that the zone markers use too.
		private readonly HashSet<string> _levelZonen = new HashSet<string>(StringComparer.Ordinal);

		// Template -> how many an active quest wants placed at a location.
		private readonly Dictionary<string, Mitbringziel> _mitbringen =
			new Dictionary<string, Mitbringziel>(StringComparer.Ordinal);

		// Template -> how many of them the player is currently carrying.
		private readonly Dictionary<string, int> _amMann =
			new Dictionary<string, int>(StringComparer.Ordinal);

		// Of those, found in raid (FiR).
		private readonly Dictionary<string, int> _amMannFir =
			new Dictionary<string, int>(StringComparer.Ordinal);

		// True in raid: at raid start the game has taken the stash out of the
		// profile. FindItem then only counts what you carry.
		private bool _lagerUngesehen;

		private void MitbringenMerken(string[] vorlagen, double menge, string questName, string[] zonen)
		{
			if (vorlagen == null)
			{
				return;
			}
			int stueck = Math.Max(1, (int)Math.Ceiling(menge));
			for (int i = 0; i < vorlagen.Length; i++)
			{
				if (string.IsNullOrEmpty(vorlagen[i]))
				{
					continue;
				}
				if (!_mitbringen.TryGetValue(vorlagen[i], out Mitbringziel ziel))
				{
					ziel = new Mitbringziel { Quest = questName ?? "", Orte = new List<KeyValuePair<string[], int>>() };
				}
				else if (!string.IsNullOrEmpty(questName) && !ziel.Quest.Contains(questName))
				{
					ziel.Quest = ziel.Quest + " / " + questName;
				}
				ziel.Orte.Add(new KeyValuePair<string[], int>(zonen, stueck));
				_mitbringen[vorlagen[i]] = ziel;
			}
		}

		/// <summary>How many pieces of this item are to be placed on the
		/// CURRENT map. Locations on other maps don't count: you don't have to
		/// pick up the propane tank for Woods on Customs - for
		/// the later Woods raid the supply in the hideout is enough.
		/// If no location is known, the quantity is counted to be safe.</summary>
		private int MengeHier(Mitbringziel ziel)
		{
			int summe = 0;
			foreach (KeyValuePair<string[], int> ort in ziel.Orte)
			{
				if (ort.Key.Length == 0 || Array.Exists(ort.Key, id => string.IsNullOrEmpty(id) || _levelZonen.Contains(id)))
				{
					summe += ort.Value;
				}
			}
			return summe;
		}

		/// <summary>Counts how many of the items to bring the
		/// player currently carries - vest, backpack, pockets, everything.
		/// Runs with the quest evaluation every few seconds, not per
		/// find: walking the inventory is too expensive for every frame.</summary>
		private void AmMannZaehlen()
		{
			_amMann.Clear();
			_amMannFir.Clear();
			_lagerUngesehen = false;
			if (_mitbringen.Count == 0 && _restBedarf.Count == 0)
			{
				return;
			}
			try
			{
				Player ich = Singleton<GameWorld>.Instance?.MainPlayer;
				Inventory inventar = ich?.Profile?.Inventory;
				if (inventar?.Equipment == null)
				{
					return;
				}
				_lagerUngesehen = inventar.Stash == null;
				// Equipment plus quest items in raid - the same
				// selection that AllQuestsCheckmarks counts as "carried" in raid.
				foreach (Item stueck in inventar.GetPlayerItems(EPlayerItems.InRaidItems))
				{
					if (stueck == null)
					{
						continue;
					}
					string v = stueck.StringTemplateId;
					if (string.IsNullOrEmpty(v) || (!_mitbringen.ContainsKey(v) && !_restBedarf.ContainsKey(v)))
					{
						continue;
					}
					int menge = Math.Max(1, stueck.StackObjectsCount);
					_amMann.TryGetValue(v, out int n);
					_amMann[v] = n + menge;
					if (stueck.MarkedAsSpawnedInSession)
					{
						_amMannFir.TryGetValue(v, out int f);
						_amMannFir[v] = f + menge;
					}
				}
			}
			catch (Exception ex)
			{
				if (_debugLog.Value)
				{
					Log.LogWarning("Bring along: inventory not readable - " + ex.Message);
				}
			}
		}

		/// <summary>Remembers a zone with its target kind. Returns false if
		/// there was nothing to remember - that tells the caller whether it
		/// still has to try the route via field names.</summary>
		private bool ZoneMerken(string zoneId, string questName, MarkerKind art)
		{
			if (string.IsNullOrEmpty(zoneId))
			{
				return false;
			}
			// If the game knows the same zone from two quests, the more
			// specific target kind wins: "place something here" says more than "walk
			// here".
			if (_wantedZones.TryGetValue(zoneId, out Zonenziel schon)
				&& schon.Art != MarkerKind.Zone && art == MarkerKind.Zone)
			{
				return true;
			}
			_wantedZones[zoneId] = new Zonenziel { Quest = questName, Art = art };
			return true;
		}

		/// <summary>Fingerprint of what is currently being searched for. If it
		/// changes, the candidates are no longer correct.</summary>
		private string ZielStand()
		{
			var sb = new System.Text.StringBuilder(256);
			foreach (KeyValuePair<string, string> p in _wantedItems)
			{
				sb.Append(p.Key).Append('=').Append(p.Value).Append(';');
			}
			sb.Append('|');
			foreach (KeyValuePair<string, int> p in _aufgabenStand)
			{
				sb.Append(p.Key).Append('=').Append(p.Value).Append(';');
			}
			sb.Append('|');
			// For bring-along items what counts is how many you carry: if you put
			// something down, other pieces in the world become interesting again.
			foreach (KeyValuePair<string, Mitbringziel> p in _mitbringen)
			{
				_amMann.TryGetValue(p.Key, out int dabei);
				sb.Append(p.Key).Append(':').Append(dabei).Append(';');
			}
			sb.Append('|');
			// Likewise for the remaining demand: if you put something away, a
			// previously hidden find is needed again.
			foreach (KeyValuePair<string, Dictionary<string, Checkmarks.Restposten>> p in _restBedarf)
			{
				_amMann.TryGetValue(p.Key, out int dabei);
				_amMannFir.TryGetValue(p.Key, out int dabeiFir);
				sb.Append(p.Key).Append(':').Append(dabei).Append('/').Append(dabeiFir);
				foreach (Checkmarks.Restposten r in p.Value.Values)
				{
					sb.Append(',').Append(r.Bekannt ? r.Rest.ToString("0.##") : "?");
				}
				sb.Append(';');
			}
			return sb.ToString();
		}

		private void KandidatenVergessen()
		{
			_kandidaten.Clear();
			_bekannt.Clear();
			_lootListeBeiSuche = null;
			_lootAnzahlBeiSuche = -1;
			_vollsucheNoetig = true;
		}

		/// <summary>Keeps the candidate list up to date. Only the
		/// full search is expensive - it runs at raid start, when the wanted
		/// things change, after a settings change and at least
		/// every minute. Otherwise only new things are checked.</summary>
		private void KandidatenPflegen(Il2CppSystem.Collections.Generic.List<IKillable> lootList)
		{
			if (lootList != _lootListeBeiSuche || Time.time >= _naechsteVollsuche)
			{
				_vollsucheNoetig = true;
			}
			if (_vollsucheNoetig)
			{
				Vollsuche(lootList);
				return;
			}
			if (lootList.Count != _lootAnzahlBeiSuche)
			{
				NeueEintraegePruefen(lootList);
			}
		}

		private void Vollsuche(Il2CppSystem.Collections.Generic.List<IKillable> lootList)
		{
			_vollsucheNoetig = false;
			_lootListeBeiSuche = lootList;
			_lootAnzahlBeiSuche = lootList.Count;
			_naechsteVollsuche = Time.time + VollsucheSpaetestens;
			_kandidaten.Clear();
			_bekannt.Clear();
			List<IKillable> eintraege = lootList.ToManagedList();
			for (int i = 0; i < eintraege.Count; i++)
			{
				IKillable eintrag = eintraege[i];
				if (eintrag == null)
				{
					continue;
				}
				_bekannt.Add(eintrag);
				if (EintragPruefen(eintrag, Vector3.zero, 0f, vollsuche: true, out bool treffer) && treffer)
				{
					_kandidaten.Add(eintrag);
				}
			}
			if (_debugLog.Value)
			{
				Log.LogInfo("Full search: " + lootList.Count + " entries, " + _kandidaten.Count + " candidates");
			}
		}

		/// <summary>The loot list has changed: remove vanished ones from the
		/// candidates, check only the NEW entries.</summary>
		private void NeueEintraegePruefen(Il2CppSystem.Collections.Generic.List<IKillable> lootList)
		{
			var jetzt = new HashSet<IKillable>();
			foreach (IKillable vorhanden in lootList.ToManagedList())
			{
				if (vorhanden != null)
				{
					jetzt.Add(vorhanden);
				}
			}
			for (int i = _kandidaten.Count - 1; i >= 0; i--)
			{
				if (!jetzt.Contains(_kandidaten[i]))
				{
					_kandidaten.RemoveAt(i);
				}
			}
			int neu = 0;
			foreach (IKillable eintrag in jetzt)
			{
				if (_bekannt.Contains(eintrag))
				{
					continue;
				}
				neu++;
				if (EintragPruefen(eintrag, Vector3.zero, 0f, vollsuche: true, out bool treffer) && treffer)
				{
					_kandidaten.Add(eintrag);
				}
			}
			_bekannt = jetzt;
			_lootAnzahlBeiSuche = lootList.Count;
			if (_debugLog.Value && neu > 0)
			{
				Log.LogInfo("Loot list changed: " + neu + " rechecked, " + _kandidaten.Count + " candidates");
			}
		}

		/// <summary>
		/// Checks ONE entry of the loot list and places markers on a hit.
		/// Return false = the entry no longer exists (picked up,
		/// destroyed). In the full search, checking is done without distance and
		/// sight; the markers are removed again right away, all that counts is
		/// WHETHER something was found (<paramref name="treffer"/>).
		/// </summary>
		private bool EintragPruefen(IKillable eintrag, Vector3 position, float num, bool vollsuche, out bool treffer)
		{
			treffer = false;
			// The loot list contains three kinds: loose items
			// (LootItem), containers (LootableContainer) and corpses
			// (Corpse, inherits from LootItem). Previously only the first was
			// checked - what lay in a crate stayed invisible.
			LootItem lootItem = eintrag as LootItem;
			LootableContainer behaelter = ((lootItem == null) ? (eintrag as LootableContainer) : null);
			Transform ort = ((lootItem != null) ? lootItem.transform : ((behaelter != null) ? behaelter.transform : null));
			if (ort == null)
			{
				return false;
			}

			int vorher = _markers.Count;
			bool weit = false;
			Vector3 position2;
			float distance;
			if (vollsuche)
			{
				position2 = ort.position;
				distance = 0f;
			}
			else
			{
				// Visual center instead of origin point: otherwise the marker sits
				// in the floor or next to the item for many models.
				position2 = Sichtmitte(ort);
				float sqrMagnitude = (position2 - position).sqrMagnitude;
				weit = sqrMagnitude > num;
				// Outside the limit only continue if wanted quest
				// items are to be shown without a limit - everything
				// else is removed again below.
				if (weit && !(_gegenstaendeOhneGrenze != null && _gegenstaendeOhneGrenze.Value))
				{
					return true;
				}
				distance = Mathf.Sqrt(sqrMagnitude);
				if (!_showThroughWalls.Value && IsBlocked(position, position2))
				{
					return true;
				}
			}

			bool istLeiche = lootItem is Corpse;
			Item wurzel = ((lootItem != null) ? lootItem.Item : behaelter?.ItemOwner?.RootItem);
			if (wurzel == null)
			{
				return true;
			}

			// 1) The item itself (only sensible for loose finds)
			if (lootItem != null && !istLeiche && !FremdesQuestItem(lootItem))
			{
				PruefeUndMerke(wurzel, lootItem.TemplateId, position2, position, distance, null);
			}

			// 2) The contents - crate, jacket, safe, corpse
			if (_inBehaeltern.Value && !(lootItem != null && !istLeiche && !(wurzel is CompoundItem)))
			{
				List<Item> inhalt = Inhalte(wurzel);
				if (inhalt != null)
				{
					string art = (istLeiche ? "in corpse" : "in container");
					foreach (Item drin in inhalt)
					{
						if (drin == null || drin == wurzel)
						{
							continue;
						}
						PruefeUndMerke(drin, drin.StringTemplateId, position2, position, distance, art);
					}
				}
			}

			if (weit)
			{
				// Beyond the limit only real quest items remain
				// (purple, QuestFlagged) - normal hand-over items (yellow) don't.
				for (int m = _markers.Count - 1; m >= vorher; m--)
				{
					if (_markers[m].Kind != MarkerKind.QuestFlagged)
					{
						_markers.RemoveAt(m);
					}
				}
			}
			treffer = _markers.Count > vorher;
			if (vollsuche && treffer)
			{
				_markers.RemoveRange(vorher, _markers.Count - vorher);
			}
			return true;
		}

		private void RefreshMarkers()
		{
			_markers.Clear();
			// The on-screen display only rebuilds its texts when the
			// markers have changed - not every frame.
			_markenStand++;
			GameWorld instance = Singleton<GameWorld>.Instance;
			if (instance == null)
			{
				if (_debugLog.Value)
				{
					Log.LogWarning("RefreshMarkers: GameWorld is null");
				}
				return;
			}
			Camera gameCamera = GetGameCamera();
			if (gameCamera == null)
			{
				// Report only on change, not ten times a second.
				if (_debugLog.Value && !_ohneKamera)
				{
					_ohneKamera = true;
					Log.LogWarning("RefreshMarkers: no camera found (EFT.CameraControl.CameraManager.Exist="
						+ EFT.CameraControl.CameraManager.Exist + ") - usually while loading.");
				}
				return;
			}
			if (_ohneKamera)
			{
				_ohneKamera = false;
				if (_debugLog.Value)
				{
					Log.LogInfo("Camera back: " + gameCamera.name);
				}
			}
			Vector3 position = gameCamera.transform.position;
			float value = _maxDistance.Value;
			var lootList = instance.LootList;
			if (lootList != null)
			{
				KandidatenPflegen(lootList);
				float num = value * value;
				// Only the candidates now - backwards, so that vanished ones
				// can be removed right away.
				for (int i = _kandidaten.Count - 1; i >= 0; i--)
				{
					if (!EintragPruefen(_kandidaten[i], position, num, vollsuche: false, out _))
					{
						_kandidaten.RemoveAt(i);
					}
				}
			}
			if (_debugLog.Value)
			{
				int dmZahl = GegenprobeDynamicMaps(instance);
				if (_checkmarksGemeldet != Checkmarks.Zustand)
				{
					_checkmarksGemeldet = Checkmarks.Zustand;
					Log.LogInfo("AllQuestsCheckmarks: " + Checkmarks.Zustand);
				}
				Log.LogInfo($"Markers: {_markers.Count} total (items) | wanted tpl: {_wantedItems.Count} | zone IDs: {_wantedZones.Count} | Dynamic Maps count: {dmZahl}");
				string jetzt = "";
				for (int k = 0; k < _markers.Count; k++)
				{
					if (k > 0)
					{
						jetzt += " ; ";
					}
					jetzt += _markers[k].Label + "@" + _markers[k].Distance.ToString("F0") + "m";
				}
				if (jetzt != _letzteListe)
				{
					_letzteListe = jetzt;
					Log.LogInfo("Found: " + ((jetzt.Length == 0) ? "(nothing)" : jetzt));
				}
			}
			if (_showZones.Value && _wantedZones.Count > 0)
			{
				// Zones are signposts: one that only appears when you are
				// almost standing in front of it no longer helps to find the way. So
				// they may skip the distance limit - it still applies
				// to items, where it keeps the image clean.
				float zonenGrenze = (_zonenOhneGrenze != null && _zonenOhneGrenze.Value)
					? float.MaxValue
					: value;
				ZonenEintragen(position, zonenGrenze);
			}

			// Extracts last: the pass only adds their state to quest-related
			// extract markers created above,
			// instead of placing them twice.
			float ausgangsGrenze = (_ausgaengeOhneGrenze != null && _ausgaengeOhneGrenze.Value)
				? float.MaxValue
				: value;
			AusgaengeEintragen(instance, position, ausgangsGrenze);

			GleicheZusammenfassen();
		}

		// Work list for merging the zones. A zone often consists of
		// SEVERAL trigger areas with the same ID - previously
		// each became its own marker, and a large area was
		// plastered with a dozen identical labels.
		private readonly Dictionary<string, Bounds> _zonenFlaechen =
			new Dictionary<string, Bounds>(StringComparer.Ordinal);

		private void ZonenEintragen(Vector3 auge, float hoechstens)
		{
			_zonenFlaechen.Clear();
			for (int j = 0; j < _triggerCache.Length; j++)
			{
				TriggerWithId ausloeser = _triggerCache[j];
				if (ausloeser == null || ausloeser.transform == null
					|| string.IsNullOrEmpty(ausloeser.Id)
					|| !_wantedZones.ContainsKey(ausloeser.Id))
				{
					continue;
				}
				Bounds flaeche = Ausloeseflaeche(ausloeser);
				if (_zonenFlaechen.TryGetValue(ausloeser.Id, out Bounds bekannt))
				{
					bekannt.Encapsulate(flaeche);
					_zonenFlaechen[ausloeser.Id] = bekannt;
				}
				else
				{
					_zonenFlaechen[ausloeser.Id] = flaeche;
				}
			}

			int gesetzt = 0;
			foreach (KeyValuePair<string, Bounds> paar in _zonenFlaechen)
			{
				Zonenziel ziel = _wantedZones[paar.Key];
				Vector3 ort = paar.Value.center;
				float entfernung = Vector3.Distance(auge, ort);
				if (entfernung > hoechstens)
				{
					continue;
				}
				gesetzt++;
				string text2 = ZonenText(ziel.Art);
				if (_showQuestName.Value && !string.IsNullOrEmpty(ziel.Quest))
				{
					text2 = text2 + " [" + ziel.Quest + "]";
				}
				_markers.Add(new Marker
				{
					Label = text2,
					Position = ort + new Vector3(0f, 0.5f, 0f),
					Distance = entfernung,
					Hoehe = ort.y - auge.y,
					Kind = ziel.Art
				});
			}

			if (_debugLog.Value)
			{
				string text = _zonenFlaechen.Count + " of " + _wantedZones.Count
					+ " zone IDs have a trigger in the level (" + _triggerCache.Length
					+ " triggers in total), " + gesetzt + " markers set";
				if (text != _letzteZonenMeldung)
				{
					_letzteZonenMeldung = text;
					Log.LogInfo("Zones: " + text);
				}
			}

			// Extracts a quest requires. They carry the name of the
			// extract along so that the extract pass finds them again.
			if (_wantedExits.Count == 0)
			{
				return;
			}
			var leitung = Singleton<GameWorld>.Instance?.ExfiltrationController;
			ExfiltrationPoint[] alle = leitung?.ExfiltrationPoints;
			if (alle == null)
			{
				return;
			}
			for (int i = 0; i < alle.Length; i++)
			{
				ExfiltrationPoint punkt = alle[i];
				if (punkt == null || punkt.Settings == null
					|| !_wantedExits.TryGetValue(punkt.Settings.Name, out string quest))
				{
					continue;
				}
				Vector3 ort = AusgangsMitte(punkt);
				float entfernung = Vector3.Distance(auge, ort);
				if (entfernung > hoechstens)
				{
					continue;
				}
				string text = "Extract " + AusgangsText(punkt.Settings.Name);
				if (_showQuestName.Value && !string.IsNullOrEmpty(quest))
				{
					text = text + " [" + quest + "]";
				}
				_markers.Add(new Marker
				{
					Label = text,
					Position = ort,
					Distance = entfernung,
					Hoehe = ort.y - auge.y,
					Kind = MarkerKind.Ausgang,
					Zustand = ZustandVon(punkt),
					AusgangsName = punkt.Settings.Name
				});
			}
		}

		/// <summary>The area a trigger really covers. Its
		/// origin point is often in a corner - for a large
		/// area the marker would otherwise be at the edge instead of the center.</summary>
		private static Bounds Ausloeseflaeche(Component ausloeser)
		{
			Bounds flaeche = new Bounds(ausloeser.transform.position, Vector3.zero);
			if (!ausloeser.gameObject.activeInHierarchy)
			{
				return flaeche;
			}
			Collider[] koerper = ausloeser.GetComponents<Collider>();
			for (int i = 0; i < koerper.Length; i++)
			{
				if (koerper[i] != null && koerper[i].enabled)
				{
					flaeche.Encapsulate(koerper[i].bounds);
				}
			}
			return flaeche;
		}

		private static string ZonenText(MarkerKind art)
		{
			switch (art)
			{
				case MarkerKind.Ablegen:
					return "Place here";
				case MarkerKind.Peilsender:
					return "Plant beacon";
				case MarkerKind.Leuchtkugel:
					return "Fire flare";
				default:
					return "Quest zone";
			}
		}

		// Work lists for bundling, kept as fields: the search run
		// goes through every 0.1 s, new memory should not be
		// requested every time.
		private readonly List<Marker> _gebuendelt = new List<Marker>(64);

		private readonly List<int> _anzahl = new List<int>(64);

		/// <summary>Merges markers with the same text at the same spot into
		/// one and appends the count.
		///
		/// WHY: on a corpse, cartridges lie in several stacks, and
		/// each stack is its own find. Without this the same line appears
		/// seven times below each other and you read none of them.
		///
		/// The location comparison matters: the same item at two
		/// different corners of the map is two finds and stays
		/// separate - otherwise you would no longer know where to
		/// walk.</summary>
		private void GleicheZusammenfassen()
		{
			if (_buendeln == null || !_buendeln.Value || _markers.Count < 2)
			{
				return;
			}

			float radius = Mathf.Max(0.1f, _buendelRadius.Value);
			float radiusQuadrat = radius * radius;

			_gebuendelt.Clear();
			_anzahl.Clear();

			for (int i = 0; i < _markers.Count; i++)
			{
				Marker jetzt = _markers[i];
				bool gefunden = false;

				for (int k = 0; k < _gebuendelt.Count; k++)
				{
					Marker vorhanden = _gebuendelt[k];
					if (vorhanden.Kind != jetzt.Kind || vorhanden.Label != jetzt.Label)
					{
						continue;
					}
					if ((vorhanden.Position - jetzt.Position).sqrMagnitude > radiusQuadrat)
					{
						continue;
					}

					_anzahl[k] = _anzahl[k] + 1;
					// The nearest find location gives position and distance
					// - that's where you walk first anyway.
					if (jetzt.Distance < vorhanden.Distance)
					{
						vorhanden.Position = jetzt.Position;
						vorhanden.Distance = jetzt.Distance;
						vorhanden.Hoehe = jetzt.Hoehe;
						_gebuendelt[k] = vorhanden;
					}
					gefunden = true;
					break;
				}

				if (!gefunden)
				{
					_gebuendelt.Add(jetzt);
					_anzahl.Add(1);
				}
			}

			_markers.Clear();
			for (int k = 0; k < _gebuendelt.Count; k++)
			{
				Marker m = _gebuendelt[k];
				if (_anzahl[k] > 1)
				{
					m.Label = m.Label + "  " + _anzahl[k] + "x";
				}
				_markers.Add(m);
			}
		}

		// --- Cross-check Dynamic Maps style --------------------------------
		// Dynamic Maps reads GameWorld.LootItems.List_0 and takes everything that
		// has Item.QuestItem set. Our source GameWorld.LootList
		// contains the same objects plus containers - so the numbers
		// have to match. If they don't, we finally
		// know where something gets lost.
		private static string _letzteListe = "";

		private static string _checkmarksGemeldet = "";

		private static bool _ohneKamera;

		private static int GegenprobeDynamicMaps(GameWorld welt)
		{
			try
			{
				var liste = welt.LootItems?._iteration;
				if (liste == null)
				{
					return -1;
				}
				int n = 0;
				foreach (LootItem li in liste.ToManagedList())
				{
					if (li != null && li.Item != null && li.Item.QuestItem)
					{
						n++;
					}
				}
				return n;
			}
			catch (Exception ex)
			{
				Log.LogWarning("Cross-check failed: " + ex.Message);
				return -1;
			}
		}

		/// <summary>Quest items are placed per player. If one lies there for a
		/// DIFFERENT profile, you can see it but
		/// not pick it up - a marker for it sends you across the
		/// map to an item that can't be touched.
		/// The game answers the question itself.</summary>
		private static bool FremdesQuestItem(LootItem fund)
		{
			try
			{
				if (fund == null || fund.Item == null || !fund.Item.QuestItem)
				{
					return false;
				}
				Player ich = Singleton<GameWorld>.Instance?.MainPlayer;
				if (ich == null || string.IsNullOrEmpty(ich.ProfileId))
				{
					return false;
				}
				return !fund.IsValidForProfile(ich.ProfileId);
			}
			catch
			{
				// When in doubt, show - rather one marker too many than one
				// too few.
				return false;
			}
		}

		private static bool IsBlocked(Vector3 from, Vector3 to)
		{
			Vector3 vector = to - from;
			float magnitude = vector.magnitude;
			if (magnitude < 0.01f)
			{
				return false;
			}
			return Physics.Raycast(from, vector.normalized, magnitude - 0.25f, 1);
		}

		// The origin point of a model is rarely where you see the
		// item - for crates and corpses it is often on the floor or
		// at a corner. Sense therefore takes the center of the renderers.
		// We do exactly that here too.
		//
		// The offset is stored LOCALLY (i.e. relative to the object), so that
		// it stays correct when the item rotates or moves. Without
		// a cache this would be too expensive: the search run goes over
		// every nearby find every 0.5 s.
		private readonly Dictionary<int, Vector3> _mitteVersatz = new Dictionary<int, Vector3>();

		private Vector3 Sichtmitte(Transform ort)
		{
			if (ort == null)
			{
				return Vector3.zero;
			}
			if (!_objektmitte.Value)
			{
				return ort.position;
			}

			int schluessel = ort.GetInstanceID();
			Vector3 lokal;
			if (!_mitteVersatz.TryGetValue(schluessel, out lokal))
			{
				lokal = MitteBerechnen(ort);
				// Don't let the map grow without bound - on a map change
				// the old IDs are worthless anyway.
				if (_mitteVersatz.Count > 4096)
				{
					_mitteVersatz.Clear();
				}
				_mitteVersatz[schluessel] = lokal;
			}
			return ort.TransformPoint(lokal);
		}

		/// <summary>Center of all visible renderers, as a local point.
		/// Without renderers the bounds, otherwise the origin plus 15 cm.</summary>
		private static Vector3 MitteBerechnen(Transform ort)
		{
			Bounds umriss = default(Bounds);
			bool erster = true;

			Renderer[] flaechen = ort.GetComponentsInChildren<Renderer>(includeInactive: false);
			for (int i = 0; i < flaechen.Length; i++)
			{
				Renderer r = flaechen[i];
				// Particles and light glows would distort the center.
				if (r == null || !r.enabled || r is ParticleSystemRenderer)
				{
					continue;
				}
				if (erster)
				{
					umriss = r.bounds;
					erster = false;
				}
				else
				{
					umriss.Encapsulate(r.bounds);
				}
			}

			if (erster)
			{
				// Some finds have no renderer of their own (e.g. when the
				// model is only loaded on looking) - then the bounds.
				Collider[] koerper = ort.GetComponentsInChildren<Collider>(includeInactive: false);
				for (int i = 0; i < koerper.Length; i++)
				{
					Collider c = koerper[i];
					if (c == null || c.isTrigger)
					{
						continue;
					}
					if (erster)
					{
						umriss = c.bounds;
						erster = false;
					}
					else
					{
						umriss.Encapsulate(c.bounds);
					}
				}
			}

			if (erster)
			{
				return ort.InverseTransformPoint(ort.position + new Vector3(0f, 0.15f, 0f));
			}
			return ort.InverseTransformPoint(umriss.center);
		}

		// The camera that really draws the image is called "FPS Camera"
		// in EFT. If you take another one - such as the weapon camera with
		// its own field of view - WorldToScreenPoint is no longer correct, and the
		// error grows the further the point is from the screen center.
		// That's exactly how the bug looked: the marker slid away when looking around.
		// AmandsSense takes Camera.main - that is the same camera.
		private static Camera _kamera;
		private static string _gemeldeteKamera;

		private static Camera GetGameCamera()
		{
			// Unity objects become invalid on map change; Unity's == comparison
			// catches that.
			if (_kamera != null && _kamera.isActiveAndEnabled)
			{
				return _kamera;
			}

			Camera gewaehlt = null;

			// 1. The one with the right name.
			try
			{
				Camera[] alle = Camera.allCameras;
				for (int i = 0; i < alle.Length; i++)
				{
					Camera c = alle[i];
					if (c != null && c.isActiveAndEnabled && c.name == "FPS Camera")
					{
						gewaehlt = c;
						break;
					}
				}
			}
			catch
			{
			}

			// 2. Like Sense: the one marked as main camera.
			if (gewaehlt == null)
			{
				Camera haupt = Camera.main;
				if (haupt != null && haupt.isActiveAndEnabled)
				{
					gewaehlt = haupt;
				}
			}

			// 3. The game's camera manager.
			if (gewaehlt == null)
			{
				try
				{
					if (EFT.CameraControl.CameraManager.Exist)
					{
						Camera c = EFT.CameraControl.CameraManager.Instance?.Camera;
						if (c != null && c.isActiveAndEnabled)
						{
							gewaehlt = c;
						}
					}
				}
				catch
				{
				}
			}

			// 4. Last fallback: any enabled one. While a raid loads
			// there is briefly none at all - hence the message
			// "keine Kamera gefunden" hundreds of times during loading.
			if (gewaehlt == null)
			{
				try
				{
					Camera[] alle = Camera.allCameras;
					for (int i = 0; i < alle.Length; i++)
					{
						if (alle[i] != null && alle[i].isActiveAndEnabled)
						{
							gewaehlt = alle[i];
							break;
						}
					}
				}
				catch
				{
				}
			}

			_kamera = gewaehlt;
			if (gewaehlt != null)
			{
				string kennung = gewaehlt.name + " (field of view " + gewaehlt.fieldOfView.ToString("F1") + ")";
				if (kennung != _gemeldeteKamera)
				{
					_gemeldeteKamera = kennung;
					Log.LogInfo("Drawing against camera: " + kennung);
				}
			}
			return gewaehlt;
		}

		private static bool _inhalteFehlerGemeldet;

		/// <summary>Enumerates the contents of a container.</summary>
		private static List<Item> Inhalte(Item wurzel)
		{
			try
			{
				return wurzel.GetAllItems()?.ToManagedList();
			}
			catch (Exception ex)
			{
				if (!_inhalteFehlerGemeldet)
				{
					_inhalteFehlerGemeldet = true;
					Log.LogWarning("Container contents not readable: " + ex.Message);
				}
				return null;
			}
		}

		/// <summary>
		/// Checks a single item and creates a marker on a hit.
		/// <paramref name="art"/> is null for loose finds,
		/// otherwise "in Behaelter" or "in Leiche".
		/// </summary>
		private void PruefeUndMerke(Item item, string vorlage, Vector3 ortWelt, Vector3 auge,
									float entfernung, string art)
		{
			if (item == null)
			{
				return;
			}
			bool questItem;
			try
			{
				questItem = item.QuestItem;
			}
			catch
			{
				return;
			}
			string questName = null;
			bool verlangt = false;
			// Does an ACTIVE quest require this item right now?
			bool ausAufgabe = _wantedItems.Count > 0 && !string.IsNullOrEmpty(vorlage)
				&& _wantedItems.TryGetValue(vorlage, out questName);
			if (!questItem && ausAufgabe)
			{
				verlangt = true;
			}
			// The quest flag hangs on the item, not on your quest book:
			// folders, hard drives and cargo ALWAYS carry it, even if the
			// related quest is long completed or not even
			// accepted yet. They then lie in the world, but can be
			// neither picked up nor used - and exactly such markers
			// stood in space without anything being there.
			//
			// Dynamic Maps goes the other way round: first the open
			// conditions, from those the locations. With this switch we do
			// the same.
			if (questItem && _nurAusAufgaben != null && _nurAusAufgaben.Value && !ausAufgabe)
			{
				return;
			}
			// What does AllQuestsCheckmarks say? The mod knows how many pieces
			// are required and how many are already in the stash.
			// First compute per quest: only what a still PENDING
			// quest requires counts as demand. If the table doesn't provide
			// the assignment, the old overall calculation stays.
			//
			// If an ACTIVE condition requires the item, the
			// progress the game keeps for it decides (already handed over, already
			// found, carried) - not the table's total. The total only
			// applies to items of later quests, for which there is
			// no game data.
			string wofuerGebraucht = "";
			string bedarfsText;
			Checkmarks.Lage lage;
			if (ausAufgabe && _restBedarf.TryGetValue(vorlage, out Dictionary<string, Checkmarks.Restposten> jeAufgabe))
			{
				_amMann.TryGetValue(vorlage, out int dabeiAlle);
				_amMannFir.TryGetValue(vorlage, out int dabeiFir);
				lage = Checkmarks.PruefenRest(vorlage, jeAufgabe.Values, dabeiFir, dabeiAlle - dabeiFir,
					_lagerUngesehen, out bedarfsText);
				if (lage == Checkmarks.Lage.Unbekannt)
				{
					// Without game data rather show than wrongly hide.
					lage = Checkmarks.Lage.NochNoetig;
				}
			}
			else
			{
				lage = Checkmarks.PruefenJeAufgabe(vorlage, AufgabeStehtAus,
					out bedarfsText, out wofuerGebraucht);
				if (lage == Checkmarks.Lage.Unbekannt)
				{
					lage = Checkmarks.Pruefen(vorlage, out bedarfsText);
					wofuerGebraucht = "";
				}
			}
			// Demand covered -> don't mark any more. Applies to
			// quest flag items too: with 15 of 15 in the stash, the
			// sixteenth no longer needs picking up.
			// BRING ALONG: an active quest wants the item placed at a location
			// (propane tank, marker ...). For that only what you carry with you
			// IN RAID counts - the supply in the hideout doesn't help here.
			// So this overrides the demand calculation, which counts the hideout
			// too and would otherwise hide the item as "enough there".
			bool mitbringen = false;
			if (!questItem && _mitbringenZeigen.Value && !string.IsNullOrEmpty(vorlage)
				&& _mitbringen.TryGetValue(vorlage, out Mitbringziel mitZiel))
			{
				_amMann.TryGetValue(vorlage, out int dabei);
				int hier = MengeHier(mitZiel);
				if (hier > 0 && dabei < hier)
				{
					mitbringen = true;
					verlangt = true;
					questName = mitZiel.Quest;
					bedarfsText = "bring " + (hier - dabei) + " more";
				}
			}
			if (_nurBenoetigte.Value && lage == Checkmarks.Lage.Erledigt && !mitbringen)
			{
				return;
			}
			// Items of later quests are in no active
			// condition - without this branch we would never find them.
			bool spaeter = false;
			if (!questItem && !verlangt && _auchSpaetere.Value
				&& lage == Checkmarks.Lage.NochNoetig)
			{
				verlangt = true;
				// IMPORTANT TO REMEMBER: the quest for it isn't even active yet.
				// Without this flag the marker looks just like one
				// for an accepted quest - you run there and wonder
				// what the item is supposed to be good for.
				spaeter = true;
				// The name comes from the same calculation that determined the
				// demand - it has looked through the open quests
				// anyway.
				if (!string.IsNullOrEmpty(wofuerGebraucht))
				{
					questName = wofuerGebraucht;
				}
			}
			// Keys and keycards: KeycardItemClass inherits from
			// EFT.InventoryLogic.Key, so one check covers both. They don't
			// depend on quests, hence a separate branch.
			if (!questItem && !verlangt && _schluessel.Value && item is EFT.InventoryLogic.Key)
			{
				int habe = Checkmarks.ImLager(vorlage);
				bool besitzt = habe > 0;
				if (besitzt && _nurFehlendeSchluessel.Value)
				{
					return;
				}
				string beschriftung = ItemName(item);
				if (!string.IsNullOrEmpty(art))
				{
					beschriftung = beschriftung + " (" + art + ")";
				}
				if (habe < 0)
				{
					beschriftung += " - stock unknown";
				}
				else if (besitzt)
				{
					beschriftung += " - you have (" + habe + ")";
				}
				_markers.Add(new Marker
				{
					Label = beschriftung,
					Position = _objektmitte.Value ? ortWelt : ortWelt + new Vector3(0f, 0.15f, 0f),
					Distance = entfernung,
					Hoehe = ortWelt.y - auge.y,
					Kind = (besitzt ? MarkerKind.SchluesselDa : MarkerKind.SchluesselFehlt)
				});
				return;
			}
			if ((questItem && !_showQuestFlagged.Value) || (verlangt && !_showQuestRequired.Value)
				|| (!questItem && !verlangt))
			{
				return;
			}
			string text = ItemName(item);
			if (_bedarfAnzeigen.Value && !string.IsNullOrEmpty(bedarfsText))
			{
				text = text + " - " + bedarfsText;
			}
			if (!string.IsNullOrEmpty(art))
			{
				text = text + " (" + art + ")";
			}
			if (_showQuestName.Value && !string.IsNullOrEmpty(questName))
			{
				text = text + " [" + questName + "]";
			}
			if (spaeter && !string.IsNullOrEmpty(_spaeterZusatz.Value))
			{
				text = text + " " + _spaeterZusatz.Value;
			}
			_markers.Add(new Marker
			{
				Label = text,
				Position = _objektmitte.Value ? ortWelt : ortWelt + new Vector3(0f, 0.15f, 0f),
				Distance = entfernung,
				Hoehe = ortWelt.y - auge.y,
				Kind = (questItem
					? MarkerKind.QuestFlagged
					: (mitbringen ? MarkerKind.Mitbringen
						: (spaeter ? MarkerKind.SpaeterNoetig : MarkerKind.QuestRequired)))
			});
		}

		/// <summary>Resolved name of an item, with fallbacks.</summary>
		private static string ItemName(Item item)
		{
			// Item.ShortName and Item.Name are only translation keys -
			// you have to resolve them via LocalizedShortName/LocalizedName.
			string n = Direkt(item, kurz: true);
			if (Untauglich(n, item))
			{
				n = Direkt(item, kurz: false);
			}
			return Untauglich(n, item) ? "Quest item" : n;
		}

		private static string Direkt(Item item, bool kurz)
		{
			try
			{
				return kurz ? item.LocalizedShortName() : item.LocalizedName();
			}
			catch
			{
				return null;
			}
		}

		/// <summary>
		/// True if nothing usable came out. If an entry is missing in the
		/// language file, the game returns the key itself, so
		/// something like "5c1d0c5f86f7744bb2683cf0 ShortName".
		/// </summary>
		private static bool Untauglich(string n, Item item)
		{
			if (string.IsNullOrEmpty(n))
			{
				return true;
			}
			if (n.EndsWith(" ShortName") || n.EndsWith(" Name"))
			{
				return true;
			}
			try
			{
				return n == item.TemplateId.ToString();
			}
			catch
			{
				return false;
			}
		}

		private struct Bildmarke
		{
			public Marker Marke;

			// Slot in _markers - used to find text and size again in the
			// cache.
			public int Index;

			public float X;

			public float Y;
		}

		private readonly List<Bildmarke> _sichtbar = new List<Bildmarke>();

		private readonly List<Rect> _belegt = new List<Rect>();

		// CACHE for the on-screen display. OnGUI runs several times
		// per frame; assembling and measuring texts costs memory that
		// shows up as stutter (garbage collection). The texts depend
		// only on name, distance and height - and those only change at the
		// next RefreshMarkers. So per marker state and font size it is
		// built exactly once.
		private int _markenStand;

		private int _textStand = -1;

		private int _textSchrift = -1;

		private readonly List<string> _anzeigeTexte = new List<string>(64);

		private readonly List<Vector2> _anzeigeGroessen = new List<Vector2>(64);

		private readonly GUIContent _messInhalt = new GUIContent();

		private static readonly NaechsteZuerst NaechsteZuerstVergleich = new NaechsteZuerst();

		/// <summary>Nearest first - as a fixed instance, because List.Sort with
		/// a lambda creates a wrapper on every call.</summary>
		private sealed class NaechsteZuerst : IComparer<Bildmarke>
		{
			public int Compare(Bildmarke a, Bildmarke b)
			{
				return a.Marke.Distance.CompareTo(b.Marke.Distance);
			}
		}

		/// <summary>Font size in real screen pixels. The setting
		/// means the size at 1080 lines; at 1800 or 2160 lines it grows
		/// along, so that the text looks the same size - and because OnGUI draws at
		/// full window resolution, it stays sharp.</summary>
		private int BildschirmSchrift()
		{
			return Mathf.Max(1, Mathf.RoundToInt(_fontSize.Value * Screen.height / 1080f));
		}

		/// <summary>Assembles the labels of all markers and measures
		/// them - once per marker state and font size.</summary>
		private void AnzeigeTexteBauen(int schrift)
		{
			if (_textStand == _markenStand && _textSchrift == schrift
				&& _anzeigeTexte.Count == _markers.Count)
			{
				return;
			}
			_textStand = _markenStand;
			_textSchrift = schrift;
			_anzeigeTexte.Clear();
			_anzeigeGroessen.Clear();
			for (int i = 0; i < _markers.Count; i++)
			{
				Marker m = _markers[i];
				string text = m.Label;
				if (_showDistance.Value)
				{
					text = text + "  " + Mathf.RoundToInt(m.Distance) + " m";
					// The distance is three-dimensional: 4 m can mean one
					// floor higher or lower. Without this hint
					// you stand "exactly at the spot" and see nothing.
					float h = m.Hoehe;
					if (h > 1.5f)
					{
						text = text + " \u2191" + Mathf.RoundToInt(h) + "m";
					}
					else if (h < -1.5f)
					{
						text = text + " \u2193" + Mathf.RoundToInt(0f - h) + "m";
					}
				}
				_messInhalt.text = text;
				Vector2 groesse = _style.CalcSize(_messInhalt);
				_anzeigeTexte.Add(text);
				_anzeigeGroessen.Add(new Vector2(Mathf.Ceil(groesse.x), Mathf.Ceil(groesse.y)));
			}
		}

		internal void OnGUI()
		{
			// In world marker mode the game engine draws, not the UI.
			if (_weltmarken != null && _weltmarken.Value)
			{
				return;
			}
			if (!_enabled.Value || _markers.Count == 0)
			{
				return;
			}
			// Drawing happens only in the Repaint pass; the other passes
			// (layout, input) would only have work with no visible effect.
			if (Event.current == null || Event.current.type != EventType.Repaint)
			{
				return;
			}
			Camera gameCamera = GetGameCamera();
			if (gameCamera == null)
			{
				return;
			}
			EnsureStyle();
			int schrift = BildschirmSchrift();
			if (_style.fontSize != schrift)
			{
				_style.fontSize = schrift;
			}
			AnzeigeTexteBauen(schrift);
			// One screen pixel at 1080 lines - outline, spacing and the
			// dot grow with the resolution.
			float pixel = Mathf.Max(1f, Mathf.Round(Screen.height / 1080f));

			// Nearest first: they get their place, farther ones
			// make way. Otherwise a 300 m find hides the one right in front of you.
			_sichtbar.Clear();
			for (int i = 0; i < _markers.Count; i++)
			{
				Marker m = _markers[i];
				// Compute via the viewport point instead of screen pixels:
				// WorldToScreenPoint returns pixels at the CAMERA'S RESOLUTION,
				// but GUI draws at the window resolution. With FSR/DLSS or
				// a resolution scale below 100 % the camera renders
				// smaller than the window - the marker then drifted away from the
				// object. WorldToViewportPoint returns 0..1 and is independent of
				// that; times Screen.width/height that is exactly the
				// conversion screen.x * Screen.width / cam.pixelWidth.
				Vector3 sicht = gameCamera.WorldToViewportPoint(m.Position);
				if (sicht.z <= 0f || sicht.x < 0f || sicht.x > 1f || sicht.y < 0f || sicht.y > 1f)
				{
					continue;   // behind the camera or off screen
				}
				_sichtbar.Add(new Bildmarke
				{
					Marke = m,
					Index = i,
					// Round to whole pixels: font rendering spreads half
					// pixels over two columns - that looks soft.
					X = Mathf.Round(sicht.x * (float)Screen.width),
					Y = Mathf.Round((1f - sicht.y) * (float)Screen.height)
				});
			}
			_sichtbar.Sort(NaechsteZuerstVergleich);

			_belegt.Clear();
			int gezeichnet = 0;
			int hoechstens = _maxLabels.Value;
			Color schatten = new Color(0f, 0f, 0f, 0.85f);
			for (int i = 0; i < _sichtbar.Count; i++)
			{
				if (hoechstens > 0 && gezeichnet >= hoechstens)
				{
					break;
				}
				Bildmarke bm = _sichtbar[i];
				string text = _anzeigeTexte[bm.Index];
				Vector2 groesse = _anzeigeGroessen[bm.Index];

				// The dot always stays where the item really is -
				// only the text makes way. If there is a symbol for the
				// target kind, it is in the same place; no special shader is
				// needed here, GUI.DrawTexture tints via
				// GUI.color.
				Texture2D zeichen = (_symboleZeigen != null && _symboleZeigen.Value ? SymbolTextur(bm.Marke.Kind) : null);
				Color farbe = ColorFor(bm.Marke);
				if (zeichen != null)
				{
					float kante = Mathf.Round(schrift + 4f * pixel);
					Color vorher = GUI.color;
					GUI.color = farbe;
					GUI.DrawTexture(new Rect(bm.X - Mathf.Round(kante * 0.5f), bm.Y - Mathf.Round(kante * 0.5f), kante, kante), zeichen);
					GUI.color = vorher;
				}
				else
				{
					float punkt = 4f * pixel;
					GUI.DrawTexture(new Rect(bm.X - punkt * 0.5f, bm.Y - punkt * 0.5f, punkt, punkt), _dot);
				}

				Rect platz = new Rect(bm.X - Mathf.Round(groesse.x * 0.5f),
									  bm.Y - groesse.y - 6f * pixel,
									  groesse.x, groesse.y);
				platz.x = Mathf.Clamp(platz.x, 0f, (float)Screen.width - groesse.x);

				// Search upward for free space, otherwise downward.
				if (!FreiMachen(ref platz, groesse.y))
				{
					continue;   // no room - better leave out than overlap
				}
				_belegt.Add(platz);

				// Leader line from the dot to the moved text, so that the
				// assignment stays unambiguous.
				float mitte = platz.y + Mathf.Round(groesse.y * 0.5f);
				if (Mathf.Abs(mitte - bm.Y) > groesse.y)
				{
					float oben = Mathf.Min(mitte, bm.Y);
					float hoch = Mathf.Abs(mitte - bm.Y);
					GUI.DrawTexture(new Rect(bm.X, oben, pixel, hoch), _dot);
				}

				// Outline: the same text four times dark, each offset by one
				// pixel, the colored one on top. Reads on a bright sky
				// just as on dark ground.
				_style.normal.textColor = new Color(schatten.r, schatten.g, schatten.b, schatten.a * farbe.a);
				GUI.Label(new Rect(platz.x - pixel, platz.y, platz.width, platz.height), text, _style);
				GUI.Label(new Rect(platz.x + pixel, platz.y, platz.width, platz.height), text, _style);
				GUI.Label(new Rect(platz.x, platz.y - pixel, platz.width, platz.height), text, _style);
				GUI.Label(new Rect(platz.x, platz.y + pixel, platz.width, platz.height), text, _style);
				_style.normal.textColor = farbe;
				GUI.Label(platz, text, _style);
				gezeichnet++;
			}
		}

		/// <summary>
		/// Shifts the label upward (alternatively downward) until
		/// it no longer overlaps any already placed one. Returns false if
		/// there is no free space within the acceptable range.
		/// </summary>
		private bool FreiMachen(ref Rect platz, float zeilenhoehe)
		{
			float schritt = Mathf.Round(zeilenhoehe + 2f);
			for (int richtung = 0; richtung < 2; richtung++)
			{
				Rect versuch = platz;
				for (int n = 0; n < 12; n++)
				{
					bool frei = true;
					for (int k = 0; k < _belegt.Count; k++)
					{
						if (versuch.Overlaps(_belegt[k]))
						{
							frei = false;
							break;
						}
					}
					if (frei && versuch.y >= 0f && versuch.yMax <= (float)Screen.height)
					{
						platz = versuch;
						return true;
					}
					versuch.y += (richtung == 0) ? (0f - schritt) : schritt;
				}
			}
			return false;
		}

		private Color ColorFor(MarkerKind kind)
		{
			return kind switch
			{
				MarkerKind.QuestRequired => _colorRequired.Value,
				MarkerKind.SpaeterNoetig => _colorSpaeter.Value,
				MarkerKind.Zone => _colorZone.Value,
				MarkerKind.SchluesselFehlt => _colorSchluesselFehlt.Value,
				MarkerKind.SchluesselDa => _colorSchluesselDa.Value,
				MarkerKind.Ablegen => ZonenFarbe(_colorAblegen),
				MarkerKind.Peilsender => ZonenFarbe(_colorPeilsender),
				MarkerKind.Leuchtkugel => ZonenFarbe(_colorLeuchtkugel),
				MarkerKind.Mitbringen => _colorMitbringen.Value,
				_ => _colorFlagged.Value,
			};
		}

		/// <summary>Location targets are the signposts: places a quest
		/// sends you to. They get priority in labelling and may skip the
		/// distance limit.</summary>
		private static bool IstOrtsziel(MarkerKind art)
		{
			switch (art)
			{
				case MarkerKind.Zone:
				case MarkerKind.Ablegen:
				case MarkerKind.Peilsender:
				case MarkerKind.Leuchtkugel:
				case MarkerKind.Ausgang:
					return true;
				default:
					return false;
			}
		}

		/// <summary>The color of a location target: either the common
		/// zone color or the kind's own. The kinds already differ
		/// by their symbol anyway - so the color may
		/// group them without anything becoming confusable.</summary>
		private Color ZonenFarbe(ConfigEntry<Color> eigene)
		{
			if (_zonenEinfarbig != null && _zonenEinfarbig.Value)
			{
				return _colorZone.Value;
			}
			return eigene.Value;
		}

		/// <summary>The same question, but with regard to the state: extracts
		/// are colored by whether they are open, counting down right now
		/// or not yet unlocked.</summary>
		private Color ColorFor(Marker marke)
		{
			if (marke.Kind != MarkerKind.Fluchtpunkt && marke.Kind != MarkerKind.Ausgang)
			{
				return ColorFor(marke.Kind);
			}
			switch (marke.Zustand)
			{
				case Ausgangszustand.Offen:
					return _colorAusgangOffen.Value;
				case Ausgangszustand.Countdown:
					return _colorAusgangCountdown.Value;
				case Ausgangszustand.Gesperrt:
					return _colorAusgangGesperrt.Value;
				default:
					// A quest-related extract without state stays in the
					// quest's color.
					return marke.Kind == MarkerKind.Ausgang
						? _colorZone.Value
						: _colorAusgangGesperrt.Value;
			}
		}

		private void EnsureStyle()
		{
			if (_style == null)
			{
				_style = new GUIStyle(GUI.skin.label)
				{
					fontSize = _fontSize.Value,
					fontStyle = FontStyle.Bold,
					alignment = TextAnchor.MiddleCenter,
					richText = false
				};
				if (_dot == null)
				{
					_dot = new Texture2D(1, 1);
					_dot.SetPixel(0, 0, Color.white);
					_dot.Apply();
				}
			}
		}

		internal void OnDestroy()
		{
			WeltmarkenAufraeumen();
			if (_dot != null)
			{
				UnityEngine.Object.Destroy(_dot);
			}
		}
	}

	/// <summary>5.0: carries Update/LateUpdate/OnGUI for the plugin.</summary>
	public class QuestItemHost : MonoBehaviour
	{
		internal static QuestItemEspPlugin Plugin;

		public QuestItemHost(IntPtr pointer) : base(pointer)
		{
		}

		private void Update() => Plugin?.Update();

		private void LateUpdate() => Plugin?.LateUpdate();

		private void OnGUI() => Plugin?.OnGUI();

		private void OnDestroy() => Plugin?.OnDestroy();
	}
}
