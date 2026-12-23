// ---------------------------------------------------------------
//  Anzeigen - when the markers may appear at all
//
//  Taken from the QuestMarkers mod by maschine (MIT). Until then
//  our ESP always drew as soon as a raid was running - also in the
//  inventory, also after death, also while aiming through a scope.
//
//  THE MOST IMPORTANT CASE IS THE SCOPE: a magnifying sight
//  draws its image with its OWN camera and its own
//  field of view. But our markers are computed against the main
//  camera. So in the lens image they sit somewhere completely different from
//  the item - worse than no marker at all, because you
//  believe them. So: off while aiming.
// ---------------------------------------------------------------
using System;
using Comfort.Common;
using EFT;
using EFT.UI.Screens;

namespace QuestItemESP
{
	public partial class QuestItemEspPlugin
	{
		private bool _gateGemeldet;

		/// <summary>May we draw now?</summary>
		private bool MarkenErlaubt()
		{
			try
			{
				Player ich = Singleton<GameWorld>.Instantiated
					? Singleton<GameWorld>.Instance.MainPlayer
					: null;
				if (ich == null)
				{
					return false;
				}

				if (_nurImEinsatzbild != null && _nurImEinsatzbild.Value)
				{
					// From the follow (third person) perspective the camera
					// we compute against is wrong.
					if (ich.PointOfView != EPointOfView.FirstPerson)
					{
						return false;
					}
					if (ich.HealthController == null || !ich.HealthController.IsAlive)
					{
						return false;
					}
					// Inventory, map, extract display: world markers
					// don't belong there.
					if (!ImEinsatzbild())
					{
						return false;
					}
				}

				if (_beiOptikAus != null && _beiOptikAus.Value && DurchOptikZielend(ich))
				{
					return false;
				}
			}
			catch (Exception ex)
			{
				if (!_gateGemeldet)
				{
					_gateGemeldet = true;
					Log.LogWarning("Display check: " + ex.GetType().Name + " - " + ex.Message
						+ " (still drawing)");
				}
				return true;
			}
			return true;
		}

		private static bool ImEinsatzbild()
		{
			try
			{
				return EftScreenManager.Instance.CheckCurrentScreen(EEftScreenType.BattleUI);
			}
			catch
			{
				// If the game no longer knows the query, rather draw than
				// stay silent.
				return true;
			}
		}

		/// <summary>Is the player currently aiming through a MAGNIFYING sight?
		/// Iron sights or a red dot don't interfere - they don't
		/// draw their own camera.</summary>
		private static bool DurchOptikZielend(Player ich)
		{
			try
			{
				if (!(ich.HandsController is Player.FirearmController waffe) || !waffe.IsAiming)
				{
					return false;
				}
				var visier = ich.ProceduralWeaponAnimation?.CurrentScope;
				return visier != null && visier.IsOptic;
			}
			catch
			{
				return false;
			}
		}
	}
}
