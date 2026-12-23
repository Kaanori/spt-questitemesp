// ---------------------------------------------------------------
//  Redraw markers - the way that works without its own layer
//
//  BACKSTORY, TWO DEAD ENDS:
//
//   1. Depth test on the material. Verifiably set (log: point
//      value 8, text value 0 - both "don't test"), and the
//      markers stayed hidden anyway. So it didn't fail
//      on the depth test, but because the markers weren't
//      drawn in the first place.
//
//   2. Own camera on its own layer. Failed because Tarkov
//      occupies ALL 32 layers - there is no free one, and a
//      foreign one would have drawn other systems' objects too.
//
//  THIS WAY: a CommandBuffer on the game camera, hooked in
//  at "AfterEverything" - i.e. after the image is completely
//  finished. It holds a DrawRenderer for every marker.
//
//  WHY THIS WORKS where everything else failed: DrawRenderer
//  draws the renderer UNCONDITIONALLY. It doesn't ask whether something
//  is in front of it, whether the camera had the object in its visibility check
//  or whether some culling discarded it. That
//  settles both possible causes at once: if the
//  marker was culled before, it is now drawn anyway;
//  if it was painted over, it now comes last.
//
//  No layer, no second camera, nothing changed in the game -
//  the buffer is simply detached again on exit.
//
//  Can be turned off under "4. Weltmarken" -> "Marken nachzeichnen".
// ---------------------------------------------------------------
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestItemESP
{
	public partial class QuestItemEspPlugin
	{
		private ConfigEntry<bool> _nachzeichnen;

		// WHEN the buffer runs. Until 22.09.2026 this was AfterEverything -
		// i.e. AFTER post-processing and upscaling. At that point
		// Tarkov has already switched the camera values for upscaling: every
		// marker appeared a second time, scaled down and shifted
		// downward, and moved toward the original as you got closer.
		// BeforeImageEffects is after all transparent things but still in the
		// resolution and projection of the scene - so the redraw
		// lies exactly on top of the normal drawing.
		private const CameraEvent PufferZeitpunkt = CameraEvent.BeforeImageEffects;

		private CommandBuffer _markenPuffer;

		// Which camera the buffer is currently on. The game camera can
		// change (menu, raid, scope), so this is tracked.
		private Camera _pufferKamera;

		private bool _pufferGemeldet;

		private bool _schriftPufferGemeldet;

		private void KameraEinstellungenAnlegen()
		{
			_nachzeichnen = base.Config.Bind("4. World markers", "Redraw markers", defaultValue: true,
				"On: the markers are drawn once more at the end of every frame,\n"
				+ "regardless of what the game culled or painted over\n"
				+ "before. This is the reliable way to see them through walls.\n"
				+ "Off: only the materials' depth test - not enough in Tarkov.");
		}

		/// <summary>Attaches the buffer to the camera currently in use, and
		/// detaches it from the previous one.</summary>
		private void PufferAnKamera(Camera haupt)
		{
			if (_markenPuffer == null)
			{
				_markenPuffer = new CommandBuffer();
				_markenPuffer.name = "QuestItemESP-Marken";
			}
			if ((Object)_pufferKamera == (Object)haupt)
			{
				return;
			}
			if (_pufferKamera != null)
			{
				_pufferKamera.RemoveCommandBuffer(PufferZeitpunkt, _markenPuffer);
			}
			_pufferKamera = haupt;
			if (_pufferKamera != null)
			{
				_pufferKamera.AddCommandBuffer(PufferZeitpunkt, _markenPuffer);
				if (!_pufferGemeldet)
				{
					_pufferGemeldet = true;
					Log.LogInfo("World markers: redraw active on camera \"" + _pufferKamera.name + "\".");
				}
			}
		}

		private void PufferAbhaengen()
		{
			if (_pufferKamera != null && _markenPuffer != null)
			{
				_pufferKamera.RemoveCommandBuffer(PufferZeitpunkt, _markenPuffer);
			}
			_pufferKamera = null;
			if (_markenPuffer != null)
			{
				_markenPuffer.Clear();
			}
		}

		/// <summary>Refills the buffer - once per frame, because the
		/// number and state of the markers change constantly.</summary>
		private void MarkenKameraAbgleichen(Camera haupt)
		{
			bool gewuenscht = (_nachzeichnen != null && _nachzeichnen.Value
				&& _weltmarken != null && _weltmarken.Value
				&& haupt != null);

			if (!gewuenscht)
			{
				PufferAbhaengen();
				return;
			}

			PufferAnKamera(haupt);
			if (_markenPuffer == null)
			{
				return;
			}

			_markenPuffer.Clear();
			// To be safe, set the camera values ourselves instead of
			// relying on what happens to apply at this point.
			_markenPuffer.SetViewProjectionMatrices(haupt.worldToCameraMatrix, haupt.projectionMatrix);

			for (int i = 0; i < _weltVorrat.Count; i++)
			{
				WeltMarke m = _weltVorrat[i];
				if (m.Objekt == null || !m.Objekt.activeSelf)
				{
					continue;
				}
				if (m.Symbol != null && m.Symbol.enabled)
				{
					_markenPuffer.DrawRenderer(m.Symbol, m.Symbol.sharedMaterial);
				}
				if (m.Strich != null && m.Strich.enabled)
				{
					_markenPuffer.DrawRenderer(m.Strich, m.Strich.sharedMaterial);
				}
				if (m.Text != null && m.Text.enabled && m.TextZeichner != null)
				{
					// The text needs more care than the sprites: the
					// TextMeshPro shader can have several passes (outline,
					// shadow, fill). Without an argument DrawRenderer only draws
					// the FIRST - and if that is empty, you see nothing.
					// So issue all passes individually.
					Material stoff = m.Text.fontMaterial;
					if (stoff != null)
					{
						int paesse = Mathf.Max(1, stoff.passCount);
						for (int pass = 0; pass < paesse; pass++)
						{
							_markenPuffer.DrawRenderer(m.TextZeichner, stoff, 0, pass);
						}

						if (!_schriftPufferGemeldet)
						{
							_schriftPufferGemeldet = true;
							Mesh netz = null;
							MeshFilter filter = m.TextZeichner.GetComponent<MeshFilter>();
							if (filter != null)
							{
								netz = filter.sharedMesh;
							}
							Log.LogInfo("World markers: redrawing text - renderers active="
								+ m.TextZeichner.enabled
								+ ", passes=" + paesse
								+ ", vertices=" + ((netz != null) ? netz.vertexCount : -1)
								+ ", Shader=\"" + ((stoff.shader != null) ? stoff.shader.name : "?") + "\"");
						}
					}
				}
			}
		}

		private void MarkenKameraAufraeumen()
		{
			PufferAbhaengen();
			if (_markenPuffer != null)
			{
				_markenPuffer.Release();
				_markenPuffer = null;
			}
		}

		/// <summary>Remains as an empty hook: there is no own layer
		/// in Tarkov, all 32 are taken. So the markers stay
		/// on the default layer.</summary>
		private void InMarkenLayer(GameObject o)
		{
		}
	}
}
