// ---------------------------------------------------------------
//  Bridge to AllQuestsCheckmarks
//
//  In the inventory the mod already computes how many pieces of an
//  item a quest requires and how many of them are already in the
//  stash ("In Stash: 5 (5 FiR) / Total needed: 15 FiR").
//  We take over exactly that calculation instead of rebuilding it.
//
//  Access via reflection: its classes are "internal", but that
//  is only a rule of the compiler - at runtime you get to them
//  without any trouble. A reference to its DLL would be the
//  worse solution: our mod would then no longer run if
//  AllQuestsCheckmarks is missing.
// ---------------------------------------------------------------
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace QuestItemESP
{
	internal static class Checkmarks
	{
		/// <summary>How an item stands with respect to the quests.</summary>
		public enum Lage
		{
			/// <summary>No information - then don't hide.</summary>
			Unbekannt,
			/// <summary>Still needed.</summary>
			NochNoetig,
			/// <summary>Demand is covered.</summary>
			Erledigt
		}

		private sealed class Bedarf
		{
			public int Fir;

			public int NonFir;
		}

		private static bool _gesucht;

		private static IDictionary _tabelle;

		private static FieldInfo _bedarfFir;

		private static FieldInfo _bedarfNonFir;

		// Per item the table also lists the quests that require
		// it - with names. That is exactly what lets you tell
		// whether a marker belongs to something active or not.
		private static FieldInfo _bedarfQuests;

		private static FieldInfo _questName;

		private static FieldInfo _questNameLokal;

		private static FieldInfo _questMenge;

		private static FieldInfo _mengeCount;

		private static FieldInfo _mengeFir;

		/// <summary>What ONE quest requires of an item.</summary>
		public struct Aufgabenbedarf
		{
			public string Id;

			public string Name;

			public int Menge;

			/// <summary>Does the piece have to be found in raid?</summary>
			public bool Fir;
		}

		private static MethodInfo _bestandMethode;

		private static FieldInfo _bestandFir;

		private static FieldInfo _bestandNonFir;

		// Its setting "Include items in PMC inventory (in raid)": only
		// if it is on does GetItemsInStash in raid also count what you
		// carry on you.
		private static FieldInfo _mitRaidSachen;

		/// <summary>What ONE active quest still needs of a template according
		/// to the game - from the condition's progress, not from the
		/// table's total.</summary>
		public struct Restposten
		{
			/// <summary>Required minus progress (value - CurrentValue).</summary>
			public double Rest;

			/// <summary>Hand-over condition (HandoverItem). False = FindItem only.</summary>
			public bool Abgabe;

			/// <summary>Does the piece have to be found in raid?</summary>
			public bool Fir;

			/// <summary>False if the game delivers no progress for the
			/// condition.</summary>
			public bool Bekannt;
		}

		public static string Zustand = "not searched yet";

		public static bool Vorhanden => _tabelle != null;

		// The demand only changes when a quest is accepted or
		// handed in - re-reading every 10 seconds is entirely enough.
		private static readonly Dictionary<string, Bedarf> Schnappschuss =
			new Dictionary<string, Bedarf>();

		private static float _schnappschussZeit = -999f;

		// The stash count is cached per template: otherwise the query would
		// run through the whole inventory ten times a second.
		private static readonly Dictionary<string, int[]> BestandsCache =
			new Dictionary<string, int[]>();

		private static float _bestandsZeit = -999f;

		private static float _suchZeit = -999f;

		private static void Suchen()
		{
			if (_gesucht)
			{
				return;
			}
			// Don't give up for good: if AllQuestsCheckmarks loads later than
			// us, access would otherwise be lost forever. Looking again every ten
			// seconds costs nothing.
			if (Time.time - _suchZeit < 10f)
			{
				return;
			}
			_suchZeit = Time.time;
			try
			{
				Assembly treffer = null;
				Assembly[] alle = AppDomain.CurrentDomain.GetAssemblies();
				for (int i = 0; i < alle.Length; i++)
				{
					string n = alle[i].GetName().Name;
					if (n != null && n.StartsWith("AllQuestsCheckmarks"))
					{
						// There are two DLLs (client and Fika). The data
						// is in the one that brings QuestsData.
						if (alle[i].GetType("AllQuestsCheckmarks.Helpers.QuestsData") != null)
						{
							treffer = alle[i];
							break;
						}
					}
				}
				if (treffer == null)
				{
					Zustand = "AllQuestsCheckmarks not loaded";
					return;
				}
				// 5.0-CHECK: AllQuestsCheckmarks doesn't exist for 5.0 yet. The bridge
				// reads its fields by name - recheck with a 5.0 version.
				Type daten = treffer.GetType("AllQuestsCheckmarks.Helpers.QuestsData");
				Type lager = treffer.GetType("AllQuestsCheckmarks.Helpers.StashHelper");
				Type posten = treffer.GetType("AllQuestsCheckmarks.Helpers.QuestsData+ItemData");
				Type zaehler = treffer.GetType("AllQuestsCheckmarks.Helpers.StashHelper+ItemsCount");
				FieldInfo f = daten?.GetField("QuestItemsByItemId",
					BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				_tabelle = f?.GetValue(null) as IDictionary;
				_bedarfFir = posten?.GetField("Fir");
				_bedarfNonFir = posten?.GetField("NonFir");
				_bedarfQuests = posten?.GetField("Quests");
				Type questWerte = treffer.GetType("AllQuestsCheckmarks.Helpers.QuestsData+QuestValues");
				_questName = questWerte?.GetField("Name");
				_questNameLokal = questWerte?.GetField("LocalizedName");
				_questMenge = questWerte?.GetField("Count");
				Type mengeTyp = treffer.GetType("AllQuestsCheckmarks.Helpers.QuestsData+QuestItems");
				_mengeCount = mengeTyp?.GetField("Count");
				_mengeFir = mengeTyp?.GetField("Fir");
				_bestandMethode = lager?.GetMethod("GetItemsInStash",
					BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				_bestandFir = zaehler?.GetField("Fir");
				_bestandNonFir = zaehler?.GetField("NonFir");
				_mitRaidSachen = treffer.GetType("AllQuestsCheckmarks.Helpers.Settings")?.GetField("IncludeRaidItems",
					BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				if (_tabelle == null || _bedarfFir == null || _bedarfNonFir == null)
				{
					_tabelle = null;
					Zustand = "QuestItemsByItemId table not readable";
					return;
				}
				_gesucht = true;
				Zustand = "connected, " + _tabelle.Count + " entries"
					+ ((_bestandMethode != null && _bestandFir != null)
						? ", stash counts available"
						: ", WITHOUT stash counts")
					+ ((_bedarfQuests != null && _questNameLokal != null && _mengeCount != null)
						? ", quest mapping available"
						: ", WITHOUT quest mapping"
							+ " (quests=" + (_bedarfQuests != null)
							+ ", name=" + (_questNameLokal != null)
							+ ", count=" + (_mengeCount != null) + ")");
			}
			catch (Exception ex)
			{
				_tabelle = null;
				Zustand = "Error: " + ex.Message;
			}
		}

		private static void SchnappschussPflegen()
		{
			if (_tabelle == null || Time.time - _schnappschussZeit < 10f)
			{
				return;
			}
			_schnappschussZeit = Time.time;
			Schnappschuss.Clear();
			try
			{
				IDictionaryEnumerator e = _tabelle.GetEnumerator();
				while (e.MoveNext())
				{
					if (e.Key == null || e.Value == null)
					{
						continue;
					}
					string id = ((MongoID)e.Key).ToString();
					if (string.IsNullOrEmpty(id))
					{
						continue;
					}
					Schnappschuss[id] = new Bedarf
					{
						Fir = (int)_bedarfFir.GetValue(e.Value),
						NonFir = (int)_bedarfNonFir.GetValue(e.Value)
					};
				}
			}
			catch (Exception ex)
			{
				QuestItemEspPlugin.Log.LogWarning("Checkmarks: could not read requirement - " + ex.Message);
			}
		}

		/// <summary>Returns {FiR, non-FiR} in the stash, or null.</summary>
		private static int[] Bestand(string vorlage)
		{
			if (_bestandMethode == null || _bestandFir == null || _bestandNonFir == null)
			{
				return null;
			}
			if (Time.time - _bestandsZeit > 5f)
			{
				_bestandsZeit = Time.time;
				BestandsCache.Clear();
			}
			if (BestandsCache.TryGetValue(vorlage, out var fertig))
			{
				return fertig;
			}
			int[] wert = null;
			try
			{
				object z = _bestandMethode.Invoke(null, new object[] { (MongoID)vorlage });
				if (z != null)
				{
					wert = new int[2]
					{
						(int)_bestandFir.GetValue(z),
						(int)_bestandNonFir.GetValue(z)
					};
				}
			}
			catch
			{
				wert = null;
			}
			BestandsCache[vorlage] = wert;
			return wert;
		}

		/// <summary>
		/// Checks whether something is still needed of this template.
		/// <paramref name="hinweis"/> is the text for the label, such as
		/// "noch 10 FiR".
		/// </summary>
		public static Lage Pruefen(string vorlage, out string hinweis)
		{
			hinweis = "";
			Suchen();
			if (_tabelle == null || string.IsNullOrEmpty(vorlage))
			{
				return Lage.Unbekannt;
			}
			SchnappschussPflegen();
			if (!Schnappschuss.TryGetValue(vorlage, out var b))
			{
				return Lage.Unbekannt;
			}
			int[] habe = Bestand(vorlage);
			if (habe == null)
			{
				// Without a stock count we only know that it is required at
				// all - then rather show than hide wrongly.
				hinweis = BedarfsText(b.Fir, b.NonFir);
				return Lage.NochNoetig;
			}
			// Same calculation as in the inventory hint: surplus
			// FiR pieces also cover the non-FiR demand.
			int restFir = b.Fir - habe[0];
			int ueberschuss = ((habe[0] > b.Fir) ? (habe[0] - b.Fir) : 0);
			int restNonFir = b.NonFir - habe[1] - ueberschuss;
			if (restFir <= 0 && restNonFir <= 0)
			{
				return Lage.Erledigt;
			}
			hinweis = BedarfsText((restFir > 0) ? restFir : 0, (restNonFir > 0) ? restNonFir : 0);
			return Lage.NochNoetig;
		}

		/// <summary>Does <see cref="Bestand"/> already count what you carry
		/// on you? Outside the raid AllQuestsCheckmarks takes the whole
		/// inventory, in raid only its stash snapshot - plus what you
		/// carry, if its setting says so. If that can't be
		/// determined, "yes" applies: then nothing is counted twice, the
		/// stock is rather underestimated and it is rather shown.</summary>
		private static bool BestandMitAmMann()
		{
			AbstractGame spiel = Singleton<AbstractGame>.Instance;
			if (spiel == null || !spiel.InRaid)
			{
				return true;
			}
			try
			{
				if (_mitRaidSachen?.GetValue(null) is ConfigEntry<bool> schalter)
				{
					return schalter.Value;
				}
			}
			catch
			{
			}
			return true;
		}

		/// <summary>
		/// Remaining demand for an item that an ACTIVE quest
		/// requires - from the progress the game keeps per condition.
		///
		/// This is how the game counts (Assembly-CSharp, ConditionsConnectorsManager):
		/// For HandoverItem, CurrentValue is what was already handed over. This
		/// calculation subtracts the stock from it - stash plus carried, for
		/// FiR conditions only FiR pieces, surplus FiR also covers
		/// non-FiR. For FindItem, CurrentValue is what lies in the
		/// inventory (plus what was already handed over by the partner hand-over), so
		/// what you carry is already in it. Only the stash is missing in raid, because the game
		/// takes it from the profile at raid start (<paramref name="lagerUngesehen"/>)
		/// - then the stash is subtracted here.
		/// </summary>
		public static Lage PruefenRest(string vorlage, ICollection<Restposten> posten,
			int amMannFir, int amMannNonFir, bool lagerUngesehen, out string hinweis)
		{
			hinweis = "";
			if (posten == null || posten.Count == 0)
			{
				return Lage.Unbekannt;
			}
			Suchen();
			int[] bestand = string.IsNullOrEmpty(vorlage) ? null : Bestand(vorlage);
			// Split the AllQuestsCheckmarks stock into stash and carried,
			// so that nothing counts twice. Without the mod we only know what is carried.
			int lagerFir = 0;
			int lagerNonFir = 0;
			if (bestand != null)
			{
				bool mitAmMann = BestandMitAmMann();
				lagerFir = Math.Max(0, bestand[0] - (mitAmMann ? amMannFir : 0));
				lagerNonFir = Math.Max(0, bestand[1] - (mitAmMann ? amMannNonFir : 0));
			}
			int habeFir = lagerFir + amMannFir;
			int habeNonFir = lagerNonFir + amMannNonFir;

			int abgabeFir = 0;
			int abgabeNonFir = 0;
			int suchFir = 0;
			int suchNonFir = 0;
			bool unbekannt = false;
			foreach (Restposten p in posten)
			{
				if (!p.Bekannt)
				{
					unbekannt = true;
					continue;
				}
				int rest = (int)Math.Ceiling(p.Rest);
				if (rest <= 0)
				{
					continue;
				}
				if (p.Abgabe)
				{
					if (p.Fir)
					{
						abgabeFir += rest;
					}
					else
					{
						abgabeNonFir += rest;
					}
					continue;
				}
				if (lagerUngesehen)
				{
					rest -= p.Fir ? lagerFir : (lagerFir + lagerNonFir);
					if (rest <= 0)
					{
						continue;
					}
				}
				if (p.Fir)
				{
					suchFir += rest;
				}
				else
				{
					suchNonFir += rest;
				}
			}
			int restFir = abgabeFir - habeFir;
			int ueberschuss = ((habeFir > abgabeFir) ? (habeFir - abgabeFir) : 0);
			int restNonFir = abgabeNonFir - habeNonFir - ueberschuss;
			int fir = Math.Max(0, restFir) + suchFir;
			int nonFir = Math.Max(0, restNonFir) + suchNonFir;
			if (unbekannt)
			{
				// For at least one quest the progress is missing - don't state
				// a number that is wrong, but don't hide either.
				return Lage.NochNoetig;
			}
			if (fir <= 0 && nonFir <= 0)
			{
				return Lage.Erledigt;
			}
			hinweis = BedarfsText(fir, nonFir);
			return Lage.NochNoetig;
		}

		private static string BedarfsText(int fir, int nonFir)
		{
			if (fir > 0 && nonFir > 0)
			{
				return "need " + fir + " FiR + " + nonFir;
			}
			if (fir > 0)
			{
				return "need " + fir + " FiR";
			}
			if (nonFir > 0)
			{
				return "need " + nonFir;
			}
			return "";
		}

		/// <summary>
		/// How many pieces of this template are in the stash (FiR and not,
		/// combined)? -1 if that can't be determined.
		/// </summary>
		public static int ImLager(string vorlage)
		{
			Suchen();
			if (string.IsNullOrEmpty(vorlage))
			{
				return -1;
			}
			int[] habe = Bestand(vorlage);
			return (habe == null) ? (-1) : (habe[0] + habe[1]);
		}

		/// <summary>Same calculation as <see cref="Pruefen"/>, but the
		/// demand is summed ONLY over the quests that are still pending -
		/// which those are is decided by the caller.
		///
		/// WHY MORE ACCURATE: <see cref="Pruefen"/> takes the grand total from the
		/// table. If two quests require the same item and one of
		/// them is no longer open for you at all, this total is too high -
		/// the item then counts as "still needed" although there is enough.
		/// The hint text states the same numbers that the tooltip in the
		/// inventory shows.</summary>
		public static Lage PruefenJeAufgabe(string vorlage, Func<string, bool> stehtAus,
			out string hinweis, out string wofuer)
		{
			hinweis = "";
			wofuer = "";
			Suchen();
			// SAFETY CATCH: without the per-quest quantities every
			// sum would be 0 - and 0 would mean "demand covered", so NO marker
			// any more, for nothing at all. Missing data must never lead to
			// "hide"; then rather the old overall calculation.
			if (_mengeCount == null || _questMenge == null)
			{
				return Lage.Unbekannt;
			}
			List<Aufgabenbedarf> aufgaben = AufgabenFuer(vorlage);
			if (aufgaben.Count == 0)
			{
				// No assignment readable - the caller uses the old calculation.
				return Lage.Unbekannt;
			}

			int noetigFir = 0;
			int noetigNonFir = 0;
			foreach (Aufgabenbedarf a in aufgaben)
			{
				if (stehtAus != null && !stehtAus(a.Id))
				{
					continue;
				}
				if (a.Fir)
				{
					noetigFir += a.Menge;
				}
				else
				{
					noetigNonFir += a.Menge;
				}
				if (string.IsNullOrEmpty(a.Name))
				{
					continue;
				}
				if (wofuer.Length == 0)
				{
					wofuer = a.Name;
				}
				else if (!wofuer.Contains(a.Name))
				{
					wofuer = wofuer + " / " + a.Name;
				}
			}

			if (noetigFir <= 0 && noetigNonFir <= 0)
			{
				// No open quest requires the piece any more.
				return Lage.Erledigt;
			}

			int[] habe = Bestand(vorlage);
			if (habe == null)
			{
				hinweis = BedarfsText(noetigFir, noetigNonFir);
				return Lage.NochNoetig;
			}
			// Surplus FiR pieces also cover the non-FiR demand -
			// the same rule as in the inventory hint.
			int restFir = noetigFir - habe[0];
			int ueberschuss = ((habe[0] > noetigFir) ? (habe[0] - noetigFir) : 0);
			int restNonFir = noetigNonFir - habe[1] - ueberschuss;
			if (restFir <= 0 && restNonFir <= 0)
			{
				return Lage.Erledigt;
			}
			hinweis = BedarfsText((restFir > 0) ? restFir : 0, (restNonFir > 0) ? restNonFir : 0);
			return Lage.NochNoetig;
		}

		/// <summary>Which quests require this item? Returns for each
		/// quest its ID and name. Empty if the table doesn't provide
		/// the assignment - then the caller has to manage
		/// without it.</summary>
		public static List<Aufgabenbedarf> AufgabenFuer(string vorlage)
		{
			var ergebnis = new List<Aufgabenbedarf>();
			Suchen();
			if (_tabelle == null || _bedarfQuests == null || string.IsNullOrEmpty(vorlage))
			{
				return ergebnis;
			}
			try
			{
				object posten = _tabelle[vorlage];
				if (posten == null)
				{
					return ergebnis;
				}
				IDictionary aufgaben = _bedarfQuests.GetValue(posten) as IDictionary;
				if (aufgaben == null)
				{
					return ergebnis;
				}
				foreach (DictionaryEntry e in aufgaben)
				{
					// The ID is a MongoID value - ToString() yields
					// the string the quest book works with too.
					string id = (e.Key != null) ? e.Key.ToString() : null;
					if (string.IsNullOrEmpty(id))
					{
						continue;
					}
					string name = null;
					if (_questNameLokal != null)
					{
						name = _questNameLokal.GetValue(e.Value) as string;
					}
					if (string.IsNullOrEmpty(name) && _questName != null)
					{
						name = _questName.GetValue(e.Value) as string;
					}
					int menge = 0;
					bool fir = false;
					if (_questMenge != null)
					{
						object zaehler = _questMenge.GetValue(e.Value);
						if (zaehler != null)
						{
							if (_mengeCount != null)
							{
								menge = Convert.ToInt32(_mengeCount.GetValue(zaehler));
							}
							if (_mengeFir != null)
							{
								fir = Convert.ToBoolean(_mengeFir.GetValue(zaehler));
							}
						}
					}
					ergebnis.Add(new Aufgabenbedarf
					{
						Id = id,
						Name = name ?? "",
						Menge = menge,
						Fir = fir
					});
				}
			}
			catch (Exception ex)
			{
				QuestItemEspPlugin.Log.LogWarning("Checkmarks: could not read quest mapping - " + ex.Message);
				_bedarfQuests = null;
			}
			return ergebnis;
		}

		/// <summary>All templates of which something is still needed.</summary>
		public static IEnumerable<string> AlleOffenen()
		{
			Suchen();
			if (_tabelle == null)
			{
				return new string[0];
			}
			SchnappschussPflegen();
			return Schnappschuss.Keys;
		}
	}
}
