// ---------------------------------------------------------------
//  Ausgaenge - this raid's extracts as markers
//
//  Rebuilt after the QuestMarkers mod by maschine (MIT). The trick
//  to it: you do NOT query all extracts of the map, but exactly
//  the list the game itself shows you on the extract display -
//  EligiblePoints(profile) for the PMC, the claimed points for
//  the Scav. So there is never an extract on screen that you aren't
//  allowed to take.
//
//  CHANCE IS NOT REVEALED: extracts whose availability
//  is rolled (chance below 100) count as "unconfirmed"
//  and get the grey color - no matter how the roll turned out.
//  Otherwise the marker would be a cheat sheet.
// ---------------------------------------------------------------
using System;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using UnityEngine;

namespace QuestItemESP
{
	public partial class QuestItemEspPlugin
	{
		private enum Ausgangszustand
		{
			Keiner,
			Offen,
			Countdown,
			Gesperrt
		}

		/// <summary>Enters this raid's extracts into the marker list.
		/// Quest-related extracts are already in there - they
		/// only get their state filled in instead of appearing
		/// twice.</summary>
		private void AusgaengeEintragen(GameWorld welt, Vector3 auge, float hoechstens)
		{
			if (_ausgaenge == null || !_ausgaenge.Value || welt == null)
			{
				return;
			}
			Player ich = welt.MainPlayer;
			if (ich == null || ich.Profile == null)
			{
				return;
			}
			try
			{
				// Deliberately var: the type of the extract management carries a
				// name that EFT renames with updates.
				var leitung = welt.ExfiltrationController;
				if (leitung == null || leitung.IsMyPlayerBanned())
				{
					return;
				}

				if (ich.Side == EPlayerSide.Savage)
				{
					// As Scav there are only the points this raid
					// has assigned to you.
					ScavExfiltrationPoint[] beansprucht = leitung.ScavExfiltrationPoints;
					if (beansprucht != null)
					{
						for (int i = 0; i < beansprucht.Length; i++)
						{
							ScavExfiltrationPoint p = beansprucht[i];
							if (p != null && p.EligibleIds != null && p.EligibleIds.Contains(ich.ProfileId))
							{
								AusgangEintragen(p, auge, hoechstens);
							}
						}
					}
					EintragenAlle(leitung.GetScavSecretExits(), auge, hoechstens);
					return;
				}

				EintragenAlle(leitung.EligiblePoints(ich.Profile), auge, hoechstens);
				// Secret extracts only appear once you have found them -
				// the game decides that, not us.
				EintragenAlle(leitung.SecretEligiblePoints(), auge, hoechstens);
			}
			catch (Exception ex)
			{
				if (!_ausgaengeGemeldet)
				{
					_ausgaengeGemeldet = true;
					Log.LogWarning("Extracts: " + ex.GetType().Name + " - " + ex.Message);
				}
			}
		}

		private void EintragenAlle(ExfiltrationPoint[] punkte, Vector3 auge, float hoechstens)
		{
			if (punkte == null)
			{
				return;
			}
			for (int i = 0; i < punkte.Length; i++)
			{
				AusgangEintragen(punkte[i], auge, hoechstens);
			}
		}

		private void AusgangEintragen(ExfiltrationPoint punkt, Vector3 auge, float hoechstens)
		{
			if (punkt == null || punkt.Settings == null || string.IsNullOrEmpty(punkt.Settings.Name))
			{
				return;
			}
			Ausgangszustand zustand = ZustandVon(punkt);
			if (zustand == Ausgangszustand.Keiner)
			{
				return;
			}
			string name = punkt.Settings.Name;

			// If a quest requires this extract, it is already in the
			// list. Then only add the state - two markers on the same
			// spot would just be clutter.
			for (int i = 0; i < _markers.Count; i++)
			{
				if (_markers[i].Kind != MarkerKind.Ausgang || _markers[i].AusgangsName != name)
				{
					continue;
				}
				Marker vorhanden = _markers[i];
				vorhanden.Zustand = zustand;
				_markers[i] = vorhanden;
				return;
			}

			Vector3 ort = AusgangsMitte(punkt);
			float entfernung = Vector3.Distance(auge, ort);
			if (entfernung > hoechstens)
			{
				return;
			}
			_markers.Add(new Marker
			{
				Label = AusgangsText(name),
				Position = ort,
				Distance = entfernung,
				Hoehe = ort.y - auge.y,
				Kind = MarkerKind.Fluchtpunkt,
				Zustand = zustand,
				AusgangsName = name
			});
		}

		/// <summary>The display name as the game writes it. If
		/// translation fails, the raw name stays - better than
		/// nothing.</summary>
		private static string AusgangsText(string name)
		{
			try
			{
				string uebersetzt = name.Localized();
				return string.IsNullOrEmpty(uebersetzt) ? name : uebersetzt;
			}
			catch
			{
				return name;
			}
		}

		/// <summary>Extracts are large areas. The origin point is often
		/// in a corner of it - the center of the trigger areas hits
		/// it much better.</summary>
		private static Vector3 AusgangsMitte(ExfiltrationPoint punkt)
		{
			Bounds flaeche = new Bounds(punkt.transform.position, Vector3.zero);
			if (!punkt.gameObject.activeInHierarchy)
			{
				return flaeche.center;
			}
			Collider[] koerper = punkt.GetComponents<Collider>();
			for (int i = 0; i < koerper.Length; i++)
			{
				if (koerper[i] != null && koerper[i].enabled)
				{
					flaeche.Encapsulate(koerper[i].bounds);
				}
			}
			return flaeche.center;
		}

		private static Ausgangszustand ZustandVon(ExfiltrationPoint punkt)
		{
			EExfiltrationStatus stand = punkt.Status;
			if (stand == EExfiltrationStatus.Countdown)
			{
				return Ausgangszustand.Countdown;
			}
			// Rolled extracts: leave grey, otherwise the color would give away
			// the roll.
			if (Ausgewuerfelt(punkt) && punkt.Settings.Chance < 100f)
			{
				return Ausgangszustand.Gesperrt;
			}
			switch (stand)
			{
				case EExfiltrationStatus.RegularMode:
				case EExfiltrationStatus.AwaitsManualActivation:
					// An extract that needs a cooperating Scav can't
					// be had solo.
					return BrauchtScav(punkt) ? Ausgangszustand.Gesperrt : Ausgangszustand.Offen;
				case EExfiltrationStatus.UncompleteRequirements:
				case EExfiltrationStatus.Pending:
					// Switch, car or train still pending.
					return Ausgangszustand.Gesperrt;
				default:
					return Ausgangszustand.Keiner;
			}
		}

		private static bool Ausgewuerfelt(ExfiltrationPoint punkt)
		{
			return !(punkt is ScavExfiltrationPoint) || punkt is SharedExfiltrationPoint;
		}

		private static bool BrauchtScav(ExfiltrationPoint punkt)
		{
			ExfiltrationRequirement[] noetig = punkt.Requirements;
			if (noetig == null)
			{
				return false;
			}
			for (int i = 0; i < noetig.Length; i++)
			{
				if (noetig[i] != null && noetig[i].Requirement == ERequirementState.ScavCooperation)
				{
					return true;
				}
			}
			return false;
		}
	}
}
