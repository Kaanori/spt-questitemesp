// ---------------------------------------------------------------
//  Weltmarken - markers as real objects in the game world
//
//  Until 20.09.2026 the ESP converted the world position of each find into
//  screen coordinates and drew the marker via OnGUI.
//  That is error-prone: you have to catch exactly the camera
//  that draws the image, and the camera's resolution
//  can differ from the window resolution. Both pushed the markers
//  away from the item, the more so the further they were
//  from the screen center.
//
//  AmandsSense does it differently and therefore right: it places a
//  real object at the find location, turns it toward the camera and scales
//  it by distance. The game engine draws it itself - so
//  nothing can slip. Exactly that is rebuilt here.
//
//  ONE DIFFERENCE TO SENSE: Sense markers are hidden by walls
//  (in the whole Sense DLL there is not a single intervention
//  in the depth test). We want to see them through walls.
//
//  A DEPTH TEST ALONE IS NOT ENOUGH FOR THAT - there are THREE hurdles, and
//  each one alone makes the marker vanish behind the wall:
//
//   1. Sprites/Default can't do it at all. In this shader
//      ZTest is fixed to LEqual, and there is no property to change it
//      from outside. A SetFloat goes nowhere. So
//      the dot now gets a material from a shader that
//      brings a controllable depth test - UI/Default calls
//      it unity_GUIZTestMode.
//
//   2. TextMeshPro resets the depth test itself. In
//      SetShaderDepth() it writes "unity_GUIZTestMode" hard to 4
//      (= only draw if nothing is in front) - and calls that on
//      every material or font change. Writing against it from outside
//      is hopeless. But TMP has a switch for it:
//      isOverlay. If it is true, the same
//      method writes a 0 (= don't test at all). We use that instead of
//      fiddling with the material.
//
//      IMPORTANT: touch tm.fontMaterial first, then set isOverlay.
//      fontMaterial creates its own copy; otherwise the
//      switch would hit the SHARED material and make every text in the
//      game show through walls.
//
//   3. Occlusion culling throws the marker out entirely. Tarkov uses
//      Umbra: what lies behind geometry is not drawn
//      at all - then the finest depth test is useless.
//      The remedy is Renderer.allowOcclusionWhenDynamic = false.
// ---------------------------------------------------------------
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;

namespace QuestItemESP
{
	public partial class QuestItemEspPlugin
	{
		// "Always" from UnityEngine.Rendering.CompareFunction - the value that
		// tells the depth test: draw, no matter what is in front.
		private const int TiefentestImmer = 8;

		private ConfigEntry<bool> _weltmarken;
		private ConfigEntry<float> _symbolGroesse;
		private ConfigEntry<float> _symbolFaktor;
		private ConfigEntry<float> _groessenGrenze;
		private ConfigEntry<float> _zonenGroessenGrenze;
		private ConfigEntry<float> _textGroesse;
		private ConfigEntry<bool> _verbindungslinie;
		private ConfigEntry<bool> _buendeln;
		private ConfigEntry<float> _buendelRadius;

		private GameObject _weltWurzel;
		private Sprite _punktBild;
		private Material _punktStoff;

		// Can the chosen material show a texture at all? Only
		// then are there symbols instead of plain dots.
		private bool _stoffKannTextur;

		private bool _shaderGemeldet;
		private bool _sichtweiteGemeldet;
		private bool _schriftGemeldet;

		// Base height of the text above the dot (local units). From here
		// it moves upward when the space is already taken.
		private const float TextGrundhoehe = 0.09f;

		/// <summary>Base height of the text as it applies NOW. A symbol
		/// is many times bigger than the old dot - if the
		/// text stayed at its old height, it would lie in the middle of the symbol.</summary>
		private float TextGrundhoeheJetzt()
		{
			if (!SymboleAktiv())
			{
				return TextGrundhoehe;
			}
			float punkthoehe = ((_punktBild != null) ? _punktBild.bounds.size.y : 0.01f);
			return TextGrundhoehe + punkthoehe * SymbolFaktor() * 0.5f;
		}

		private bool SymboleAktiv()
		{
			return _symboleZeigen != null && _symboleZeigen.Value && _stoffKannTextur;
		}

		private float SymbolFaktor()
		{
			return (_symbolFaktor != null) ? Mathf.Max(1f, _symbolFaktor.Value) : 1f;
		}

		// Thickness of the connecting line, also in local units.
		// The dot itself is one unit wide - so the line is a good
		// third of that and thus clearly thinner.
		private const float StrichBreite = 0.0035f;

		// Lines shorter than this value are omitted: for a text
		// that didn't have to move at all, the line would just be a blob
		// right above the dot.
		private const float StrichMindest = 0.03f;

		private readonly List<Entzerrung> _entzerrung = new List<Entzerrung>(64);
		private readonly List<Rect> _weltBelegt = new List<Rect>(64);

		private struct Entzerrung
		{
			public WeltMarke Marke;

			public float Entfernung;

			// Location targets get their name first - see NamenEntzerren.
			public bool Vorrang;
		}
		private readonly List<WeltMarke> _weltVorrat = new List<WeltMarke>();

		private sealed class WeltMarke
		{
			public GameObject Objekt;

			public SpriteRenderer Symbol;

			public SpriteRenderer Strich;

			public TextMeshPro Text;

			// The text's renderer, remembered once. The redraw
			// needs it every frame - GetComponent would be too expensive there.
			public Renderer TextZeichner;

			// What this marker stands for. The de-cluttering needs it to
			// let location targets keep their name.
			public MarkerKind Art;

			// Where the target REALLY is. The object itself may stand moved closer
			// to the camera - see SICHTWEITE in LateUpdate.
			public Vector3 EchterOrt;
		}

		private void WeltmarkenEinstellungenAnlegen()
		{
			KameraEinstellungenAnlegen();

			// Belongs to the display and applies in BOTH modes -
			// world markers as well as UI display.
			_buendeln = base.Config.Bind("3. Display", "Combine identical", defaultValue: true,
				"Combines several identical finds in the same place into one line\n"
				+ "and appends the count (e.g. \"M855 - need 257  7x\").\n"
				+ "Ammo on a corpse lies in several stacks - without this\n"
				+ "the same line appears seven times in a row.");
			_buendelRadius = base.Config.Bind("3. Display", "Combine within", 2f,
				new ConfigDescription("Up to which distance (meters) two identical finds count\n"
					+ "as the same place. Larger combines more, but can\n"
					+ "merge two separate stashes into one.",
					new AcceptableValueRange<float>(0.5f, 20f)));
			// NEW KEY (02.11.2026): the default is now the screen
			// display. For a known key BepInEx always reads the
			// stored value - a changed default alone would have had no effect for
			// anyone who already has the old switch in their cfg.
			// The old entry "Marken in der Welt zeichnen" stays
			// orphaned in the file and is no longer read.
			_weltmarken = base.Config.Bind("4. World markers", "Draw markers as objects in the world", defaultValue: false,
				"Off (default): dot and text are drawn on the overlay at full\n"
				+ "screen resolution - sharp, also with FSR/DLSS.\n"
				+ "On: the marker is a real object at the find, as in Sense. It is then\n"
				+ "rendered with the scene at render resolution and upscaled and\n"
				+ "smoothed with it (FSR/DLSS, TAA) - so it looks softer.");
			_symbolGroesse = base.Config.Bind("4. World markers", "Dot size", 0.035f,
				new ConfigDescription("Size of the dot. Applies evenly at every distance.",
					new AcceptableValueRange<float>(0.005f, 0.2f)));
			_symbolFaktor = base.Config.Bind("4. World markers", "Symbol size", 30f,
				new ConfigDescription("How much larger the symbol is than the old dot.\n"
					+ "The dot was a solid blob of color, still noticeable at half a\n"
					+ "pixel; a symbol consists of thin lines and needs\n"
					+ "many times the area to be readable. 30 gives about 18\n"
					+ "pixels height at 30 meters. Only applies when symbols are shown.",
					new AcceptableValueRange<float>(1f, 120f)));
			_groessenGrenze = base.Config.Bind("4. World markers", "Size limit", 40f,
				new ConfigDescription("Beyond this distance (meters) the marker stops growing.\n"
					+ "Without a limit, far markers would become huge.",
					new AcceptableValueRange<float>(5f, 200f)));
			_zonenGroessenGrenze = base.Config.Bind("4. World markers", "Size limit for zones", 1000f,
				new ConfigDescription("The same for location objectives - go there, place, beacon,\n"
					+ "flare, extract. The value is deliberately high: a zone should\n"
					+ "still appear the same size at 300 meters, because that is\n"
					+ "exactly when you look for it. At 40 (as above) it would only be\n"
					+ "a good two pixels there and practically invisible.",
					new AcceptableValueRange<float>(5f, 2000f)));
			_verbindungslinie = base.Config.Bind("4. World markers", "Connecting line", defaultValue: true,
				"Draws a thin line from the name down to the dot.\n"
				+ "Helpful once names have to move far out of the way to avoid\n"
				+ "covering each other - otherwise it is unclear which name\n"
				+ "belongs to which find.");
			_textGroesse = base.Config.Bind("4. World markers", "Font size", 2.2f,
				new ConfigDescription("Font size of the label on the marker.",
					new AcceptableValueRange<float>(0.5f, 8f)));
		}

		// What the depth test property is called depends on the shader:
		// UI/Default calls it unity_GUIZTestMode, the TextMeshPro shaders
		// _ZTestMode, Hidden/Internal-Colored simply _ZTest. We
		// try all three.
		private static readonly string[] TiefentestNamen =
		{
			"unity_GUIZTestMode",
			"_ZTestMode",
			"_ZTest"
		};

		/// <summary>Sets a material's depth test to "always draw".
		/// Returns whether the shader allows that at all - that is exactly
		/// where it failed before, without anyone noticing.</summary>
		private static bool DurchWaendeZeichnen(Material stoff)
		{
			if (stoff == null)
			{
				return false;
			}
			bool gesetzt = false;
			for (int i = 0; i < TiefentestNamen.Length; i++)
			{
				if (stoff.HasProperty(TiefentestNamen[i]))
				{
					stoff.SetFloat(TiefentestNamen[i], TiefentestImmer);
					gesetzt = true;
				}
			}
			// Draw after everything else, so that the marker isn't painted over by
			// transparent surfaces (glass, smoke).
			stoff.renderQueue = 4000;
			return gesetzt;
		}

		/// <summary>Takes a renderer out of occlusion culling.
		/// Without this the marker behind geometry is not even
		/// drawn - the depth test then never gets a turn.</summary>
		private static void NichtWegkuerzen(Renderer zeichner)
		{
			if (zeichner == null)
			{
				return;
			}
			zeichner.allowOcclusionWhenDynamic = false;
			zeichner.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			zeichner.receiveShadows = false;
			// All the way to the front within the draw order.
			zeichner.sortingOrder = 32767;
		}

		/// <summary>Builds the shared material for the dot.
		/// Sprites/Default is ruled out - see hurdle 1 in the header. Taken
		/// is the first shader that has a controllable depth test;
		/// which one it became is shown, with logging on, in the
		/// BepInEx window.</summary>
		private Material PunktStoffBauen()
		{
			// Order by capability, not by preference: a shader
			// is only usable here if it can draw THROUGH WALLS. If it
			// can also do a texture, there are symbols instead of dots - that is exactly
			// where it failed so far, because Hidden/Internal-Colored, our
			// fallback in Tarkov, only knows the vertex color.
			//
			// "GUI/Text Shader" is the special case that brings both: it
			// has ZTest Always built in FIXED (so no property you
			// could set - HasProperty dutifully reports "no") and takes
			// the texture as an alpha mask, while the color comes from the
			// vertex color. Exactly the combination a single-color
			// symbol needs.
			string[] kandidaten = { "GUI/Text Shader", "UI/Default", "Sprites/Default", "Hidden/Internal-Colored" };
			bool[] tiefentestFest = { true, false, false, false };
			for (int i = 0; i < kandidaten.Length; i++)
			{
				Shader shader = Shader.Find(kandidaten[i]);
				if (shader == null)
				{
					continue;
				}
				Material stoff = new Material(shader);
				if (!DurchWaendeZeichnen(stoff) && !tiefentestFest[i])
				{
					// Can't do a depth test - next candidate.
					Object.Destroy(stoff);
					continue;
				}
				_stoffKannTextur = stoff.HasProperty("_MainTex");
				// Hidden/Internal-Colored by default draws opaque and with
				// depth writing. Both would be wrong here.
				if (stoff.HasProperty("_SrcBlend"))
				{
					stoff.SetFloat("_SrcBlend", 5f); // SrcAlpha
				}
				if (stoff.HasProperty("_DstBlend"))
				{
					stoff.SetFloat("_DstBlend", 10f); // OneMinusSrcAlpha
				}
				if (stoff.HasProperty("_ZWrite"))
				{
					stoff.SetFloat("_ZWrite", 0f);
				}
				// Deliberately without a debug switch: the line runs only a
				// single time and answers the question of why symbols
				// appear or don't.
				if (!_shaderGemeldet)
				{
					_shaderGemeldet = true;
					float gesetzt = -1f;
					for (int k = 0; k < TiefentestNamen.Length; k++)
					{
						if (stoff.HasProperty(TiefentestNamen[k]))
						{
							gesetzt = stoff.GetFloat(TiefentestNamen[k]);
							break;
						}
					}
					Log.LogInfo("World markers: dot shader \"" + kandidaten[i]
						+ "\", depth test " + (tiefentestFest[i] ? "fixed to Always" : "controllable, value=" + gesetzt)
						+ " (8 = through walls), texture "
						+ (_stoffKannTextur ? "possible - symbols on" : "NOT possible - dots only")
						// GUI/Text Shader takes its color from the material
						// property _Color instead of the vertex color. If that
						// is the case, all symbols are tinted the same - then
						// a MaterialPropertyBlock per marker is needed.
						+ ", _Color " + (stoff.HasProperty("_Color") ? "present" : "not present") + ".");
				}
				return stoff;
			}
			Log.LogWarning("World markers: no shader with a controllable depth test found - "
				+ "dots stay hidden behind walls.");
			return null;
		}

		private Shader _schriftUeberShader;

		private bool _schriftUeberGesucht;

		/// <summary>Makes sure the TEXT goes through walls.
		///
		/// WHY NOT AS BEFORE: isOverlay sets unity_GUIZTestMode to 0,
		/// and 0 is supposed to mean "don't test". In Tarkov, however, it acts like
		/// a normal depth test - on 23.09.2026 the symbol went through the
		/// wall, while the text next to it was cut up by bars.
		/// As long as the redraw ran at the very end of the frame, this didn't
		/// show; since it runs before post-processing, the
		/// depth buffer counts again.
		///
		/// Solution as with the symbol: a shader that has "always draw" built in
		/// FIXED. TextMesh Pro brings it along ("Distance Field
		/// Overlay"), and it is in the game. Fallback if it is missing: set the
		/// value by hand to 8 (= Always) after isOverlay.</summary>
		private void SchriftDurchWaende(Material stoff)
		{
			if (stoff == null)
			{
				return;
			}
			if (!_schriftUeberGesucht)
			{
				_schriftUeberGesucht = true;
				_schriftUeberShader = Shader.Find("TextMeshPro/Distance Field Overlay");
				if (_schriftUeberShader == null)
				{
					// TextMesh Pro puts it in its Resources folder.
					_schriftUeberShader = Resources.Load<Shader>("Shaders/TMP_SDF Overlay");
				}
				Log.LogInfo("World markers: text overlay shader "
					+ ((_schriftUeberShader != null) ? "found - text shows through walls"
						: "NOT found - falling back to depth test value 8"));
			}
			if (_schriftUeberShader != null && stoff.shader != _schriftUeberShader)
			{
				stoff.shader = _schriftUeberShader;
			}
			// Set the values in any case too - does no harm with the overlay
			// shader and is the fallback if it is missing. IMPORTANT:
			// AFTER isOverlay, otherwise TextMesh Pro writes the 0 over it.
			DurchWaendeZeichnen(stoff);
		}

		private WeltMarke WeltmarkeBauen()
		{
			if (_weltWurzel == null)
			{
				_weltWurzel = new GameObject("QuestItemESP-Marken");
				Object.DontDestroyOnLoad(_weltWurzel);
			}
			if (_punktBild == null)
			{
				Texture2D bild = new Texture2D(1, 1);
				bild.SetPixel(0, 0, Color.white);
				bild.Apply();
				_punktBild = Sprite.Create(bild, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f));
			}

			GameObject wurzel = new GameObject("Marke");
			wurzel.transform.SetParent(_weltWurzel.transform, worldPositionStays: false);

			GameObject punkt = new GameObject("Punkt");
			punkt.transform.SetParent(wurzel.transform, worldPositionStays: false);
			SpriteRenderer sr = punkt.AddComponent<SpriteRenderer>();
			sr.sprite = _punktBild;
			if (_punktStoff == null)
			{
				_punktStoff = PunktStoffBauen();
			}
			if (_punktStoff != null)
			{
				// Deliberately sharedMaterial: all markers share the one
				// material. The color is in sr.color (vertex color), not
				// in the material - otherwise every marker would need its own copy.
				sr.sharedMaterial = _punktStoff;
			}
			else
			{
				DurchWaendeZeichnen(sr.material);
			}
			NichtWegkuerzen(sr);

			// The line is the same 1x1 dot, only stretched narrow and long.
			// No LineRenderer needed: the marker is always turned to the image plane
			// and the text only moves vertically - so the line
			// always stands exactly upright.
			GameObject strich = new GameObject("Strich");
			strich.transform.SetParent(wurzel.transform, worldPositionStays: false);
			SpriteRenderer str = strich.AddComponent<SpriteRenderer>();
			str.sprite = _punktBild;
			if (_punktStoff != null)
			{
				str.sharedMaterial = _punktStoff;
			}
			else
			{
				DurchWaendeZeichnen(str.material);
			}
			NichtWegkuerzen(str);
			str.enabled = false;

			GameObject schrift = new GameObject("Schrift");
			schrift.transform.SetParent(wurzel.transform, worldPositionStays: false);
			// Slightly above the dot, so that the text doesn't cover the item.
			schrift.transform.localPosition = new Vector3(0f, TextGrundhoeheJetzt(), 0f);
			TextMeshPro tm = schrift.AddComponent<TextMeshPro>();
			tm.alignment = TextAlignmentOptions.Center;
			tm.enableWordWrapping = false;
			tm.overflowMode = TextOverflowModes.Overflow;
			tm.fontSize = _textGroesse.Value;
			tm.rectTransform.sizeDelta = new Vector2(20f, 1.5f);
			// Order is crucial: fontMaterial FIRST - that creates
			// the own material copy. Only then isOverlay, otherwise
			// the switch would hit the shared material of the whole game.
			Material schriftStoff = tm.fontMaterial;
			tm.isOverlay = true;
			SchriftDurchWaende(schriftStoff);
			Renderer schriftZeichner = tm.GetComponent<Renderer>();
			NichtWegkuerzen(schriftZeichner);

			if (_debugLog != null && _debugLog.Value && !_schriftGemeldet)
			{
				_schriftGemeldet = true;
				Shader sh = ((schriftStoff != null) ? schriftStoff.shader : null);
				float wert = ((schriftStoff != null && schriftStoff.HasProperty("unity_GUIZTestMode"))
					? schriftStoff.GetFloat("unity_GUIZTestMode")
					: -1f);
				Log.LogInfo("World markers: text shader \""
					+ ((sh != null) ? sh.name : "?")
					+ "\", isOverlay=" + tm.isOverlay
					+ ", unity_GUIZTestMode=" + wert
					+ " (0 or 8 = through walls, 4 = occluded)");
			}

			WeltMarke m = new WeltMarke
			{
				Objekt = wurzel,
				Symbol = sr,
				Strich = str,
				Text = tm,
				TextZeichner = schriftZeichner
			};
			// Into its own layer, so that the marker camera finds it and
			// nobody else draws it.
			InMarkenLayer(wurzel);

			_weltVorrat.Add(m);
			return m;
		}

		/// <summary>Attaches the symbol of its target kind to the marker. If the
		/// shader can't do textures, the plain dot stays - then
		/// only the colors differ.</summary>
		private void SymbolSetzen(WeltMarke marke, MarkerKind art)
		{
			if (marke.Symbol == null)
			{
				return;
			}
			Sprite gewuenscht = _punktBild;
			bool mitZeichen = false;
			if (SymboleAktiv())
			{
				Sprite zeichen = SymbolBild(art);
				if (zeichen != null)
				{
					gewuenscht = zeichen;
					mitZeichen = true;
				}
			}
			// Only assign on change: SpriteRenderer.sprite otherwise rebuilds its
			// mesh on every pass.
			if (marke.Symbol.sprite != gewuenscht)
			{
				marke.Symbol.sprite = gewuenscht;
			}

			// A symbol has to be MUCH bigger than the old dot. That was
			// a solid color blob and at 30 meters barely half a
			// pixel high - still guessable as a blob, invisible
			// as a line drawing. The factor sits on the symbol itself, not on the
			// root: line and text should keep their size.
			float soll = mitZeichen ? SymbolFaktor() : 1f;
			if (!Mathf.Approximately(marke.Symbol.transform.localScale.x, soll))
			{
				marke.Symbol.transform.localScale = Vector3.one * soll;
			}

			if (!_zeichenGemeldet && mitZeichen)
			{
				_zeichenGemeldet = true;
				Texture2D t = marke.Symbol.sprite.texture;
				Log.LogInfo("World markers: first symbol set - \"" + marke.Symbol.sprite.name
					+ "\", texture " + ((t != null) ? t.width + "x" + t.height : "MISSING")
					+ ", height " + marke.Symbol.sprite.bounds.size.y.ToString("F4")
					+ " units, factor " + soll.ToString("F0") + ".");
			}
		}

		private bool _zeichenGemeldet;

		/// <summary>Brings the world objects up to date with the marker list.
		/// Objects are reused instead of rebuilt every time -
		/// constantly creating and discarding would stutter.</summary>
		private void WeltmarkenAbgleichen()
		{
			if (_weltmarken == null || !_weltmarken.Value)
			{
				WeltmarkenVerstecken();
				return;
			}

			int gebraucht = (_enabled.Value ? _markers.Count : 0);
			for (int i = 0; i < gebraucht; i++)
			{
				WeltMarke m = ((i < _weltVorrat.Count) ? _weltVorrat[i] : WeltmarkeBauen());
				Marker quelle = _markers[i];

				m.EchterOrt = quelle.Position;
				m.Objekt.transform.position = quelle.Position;
				if (!m.Objekt.activeSelf)
				{
					m.Objekt.SetActive(value: true);
				}

				Color farbe = ColorFor(quelle);
				m.Symbol.color = farbe;
				m.Art = quelle.Kind;
				SymbolSetzen(m, quelle.Kind);
				if (m.Strich != null)
				{
					// A bit paler than dot and text - the line should
					// guide, not jump out.
					Color blass = farbe;
					blass.a = farbe.a * 0.55f;
					m.Strich.color = blass;
				}

				string text = quelle.Label;
				if (_showDistance.Value)
				{
					text = text + "  " + Mathf.RoundToInt(quelle.Distance) + " m";
				}
				if (m.Text.text != text)
				{
					m.Text.text = text;
					// TextMeshPro rebuilds its material on wrapping and
					// throws the setting away in doing so - so reapply.
					SchriftDurchWaende(m.Text.fontMaterial);
					// Measure again immediately: the de-cluttering below needs the
					// real dimensions in this very frame, otherwise it computes with
					// those of the previous text.
					m.Text.ForceMeshUpdate();
				}
				m.Text.color = farbe;
				if (!Mathf.Approximately(m.Text.fontSize, _textGroesse.Value))
				{
					m.Text.fontSize = _textGroesse.Value;
				}
			}

			for (int i = gebraucht; i < _weltVorrat.Count; i++)
			{
				if (_weltVorrat[i].Objekt.activeSelf)
				{
					_weltVorrat[i].Objekt.SetActive(value: false);
				}
			}
		}

		private void WeltmarkenVerstecken()
		{
			for (int i = 0; i < _weltVorrat.Count; i++)
			{
				if (_weltVorrat[i].Objekt != null && _weltVorrat[i].Objekt.activeSelf)
				{
					_weltVorrat[i].Objekt.SetActive(value: false);
				}
			}
		}

		/// <summary>Orientation and size - every frame, after the camera.
		/// LateUpdate, because the camera can still be moved in Update.</summary>
		internal void LateUpdate()
		{
			if (_weltmarken == null || !_weltmarken.Value || _weltVorrat.Count == 0)
			{
				return;
			}
			Camera kamera = GetGameCamera();
			if (kamera == null)
			{
				return;
			}
			Transform blick = kamera.transform;
			Vector3 augen = blick.position;

			_entzerrung.Clear();
			for (int i = 0; i < _weltVorrat.Count; i++)
			{
				GameObject o = _weltVorrat[i].Objekt;
				if (o == null || !o.activeSelf)
				{
					continue;
				}
				// Exactly parallel to the image plane - that's how Sense does it too.
				// LookAt would be slightly skewed, because it turns toward the camera position
				// instead of the view direction.
				o.transform.rotation = blick.rotation;

				// SICHTWEITE: the camera draws nothing beyond its
				// far limit (farClipPlane). This limit is a PLANE,
				// what is measured is the depth straight ahead, not the true distance.
				// A zone at 505 m was therefore visible at the screen edge (depth 374 m)
				// and vanished as soon as you looked at it (depth 505 m)
				// - reported on 23.09.2026.
				// Remedy: if the target is too far, the marker stands closer to the camera
				// on the SAME line of sight. Because it is scaled along
				// with the distance below, it looks exactly the same in the
				// image; the label still states the true
				// distance, which comes from the marker list.
				Vector3 ziel = _weltVorrat[i].EchterOrt;
				Vector3 weg = ziel - augen;
				float echteEntfernung = weg.magnitude;
				float reichweite = kamera.farClipPlane * 0.8f;
				if (!_sichtweiteGemeldet)
				{
					_sichtweiteGemeldet = true;
					Log.LogInfo("World markers: camera view distance " + kamera.farClipPlane.ToString("F0")
						+ " m - markers farther away are pulled in to " + reichweite.ToString("F0") + " m.");
				}
				if (echteEntfernung > reichweite && echteEntfernung > 0.01f)
				{
					o.transform.position = augen + weg * (reichweite / echteEntfernung);
				}
				else if (o.transform.position != ziel)
				{
					o.transform.position = ziel;
				}

				// Grow with the distance, so that the marker looks the same size at every
				// distance - up to the limit.
				float entfernung = Vector3.Distance(augen, o.transform.position);
				// From this distance the limit keeps the marker at the
				// same world size - in the IMAGE it then shrinks again,
				// and quickly: at 300 m, of 18 pixels only
				// 2.4 remain. A solid dot could still just be guessed like that,
				// a line drawing no longer.
				//
				// For location targets that is wrong: a quest zone is almost
				// always far away, and that is exactly when you need it. So it gets
				// its own, much wider limit - that way it stays
				// the same size in the image, however far.
				float grenze = IstOrtsziel(_weltVorrat[i].Art)
					? _zonenGroessenGrenze.Value
					: _groessenGrenze.Value;
				float faktor = Mathf.Min(grenze, entfernung) * _symbolGroesse.Value;
				o.transform.localScale = Vector3.one * Mathf.Max(faktor, 0.001f);

				_entzerrung.Add(new Entzerrung
				{
					Marke = _weltVorrat[i],
					Entfernung = echteEntfernung,
					Vorrang = IstOrtsziel(_weltVorrat[i].Art)
				});
			}

			NamenEntzerren(kamera, blick);
			MarkenKameraAbgleichen(kamera);
		}

		/// <summary>Makes sure the labels don't
		/// cover each other.
		///
		/// WHY NEEDED: the markers stand at their find locations. If
		/// several finds lie in the same view direction - such as a row of
		/// crates or a house full of items - their names land on
		/// one line on top of each other in the image and none is readable any more.
		/// So the dots stay where they are; only the text moves
		/// upward. Same idea as FreiMachen in the old
		/// UI display, but in viewport space (0 to 1) instead of
		/// pixels - that makes it independent of resolution scaling.
		///
		/// Nearest first: the find right in front of you gets its place,
		/// farther ones make way.</summary>
		private void NamenEntzerren(Camera kamera, Transform blick)
		{
			// Location targets first, among them the nearest first. REASON: above the
			// limit only the TEXT is dropped, the symbol stays.
			// Zones are almost always farther away than the items right in front of
			// your nose - sorted purely by distance they would lose their
			// name first, and a signpost without a label is
			// useless.
			_entzerrung.Sort(delegate (Entzerrung a, Entzerrung b)
			{
				if (a.Vorrang != b.Vorrang)
				{
					return a.Vorrang ? -1 : 1;
				}
				return a.Entfernung.CompareTo(b.Entfernung);
			});
			_weltBelegt.Clear();

			int erlaubt = Mathf.Max(0, _maxLabels.Value);
			// What is counted is what is REALLY labelled on screen - not the
			// position in the list. Until 23.09.2026 the list position counted: since
			// zones have priority and no distance limit any more, the
			// zones of the whole map - including those behind you - took all slots,
			// and the items right in front of you stood there without names.
			int vergeben = 0;

			for (int i = 0; i < _entzerrung.Count; i++)
			{
				WeltMarke marke = _entzerrung[i].Marke;
				TextMeshPro schrift = marke.Text;
				if (schrift == null)
				{
					continue;
				}
				if (string.IsNullOrEmpty(schrift.text))
				{
					// Above the limit only show the dot - rather
					// twelve readable names than forty lines.
					SchriftAus(marke);
					continue;
				}

				// Always go back to the base height first. Without this the
				// offset of the last frame would be carried along and the text
				// would drift further up frame by frame.
				schrift.transform.localPosition = new Vector3(0f, TextGrundhoeheJetzt(), 0f);

				Rect platz;
				float lokalProSicht;
				if (!SchriftFlaeche(kamera, blick, schrift, out platz, out lokalProSicht))
				{
					// Not on screen - takes no slot.
					SchriftAus(marke);
					continue;
				}
				if (vergeben >= erlaubt)
				{
					// Above the limit only show the symbol - rather
					// twelve readable names than forty lines.
					SchriftAus(marke);
					continue;
				}

				float grund = platz.y;
				float schritt = platz.height + 0.004f;
				bool frei = false;

				// Move upward first, then downward.
				for (int richtung = 0; richtung < 2 && !frei; richtung++)
				{
					Rect versuch = platz;
					for (int n = 0; n < 12; n++)
					{
						if (!Ueberlappt(versuch) && versuch.y >= 0f && versuch.yMax <= 1f)
						{
							platz = versuch;
							frei = true;
							break;
						}
						versuch.y += ((richtung == 0) ? schritt : (0f - schritt));
					}
				}

				if (!frei)
				{
					SchriftAus(marke);
					continue;
				}

				float versatz = (platz.y - grund) * lokalProSicht;
				schrift.transform.localPosition = new Vector3(0f, TextGrundhoeheJetzt() + versatz, 0f);
				schrift.enabled = true;
				_weltBelegt.Add(platz);
				vergeben++;

				// The line ends at the bottom edge of the text, not in
				// its middle - otherwise it would run into the letters.
				// textBounds.min.y is negative, hence a plus.
				StrichSetzen(marke, TextGrundhoeheJetzt() + versatz + schrift.textBounds.min.y);
			}
		}

		/// <summary>Hides the text and its line. The dot
		/// stays - you should still see where the find is.</summary>
		private static void SchriftAus(WeltMarke marke)
		{
			if (marke.Text != null && marke.Text.enabled)
			{
				marke.Text.enabled = false;
			}
			if (marke.Strich != null && marke.Strich.enabled)
			{
				marke.Strich.enabled = false;
			}
		}

		/// <summary>Stretches the connecting line from the dot (height 0) to
		/// the bottom edge of the text.</summary>
		private void StrichSetzen(WeltMarke marke, float bisHoehe)
		{
			if (marke.Strich == null)
			{
				return;
			}
			if (_verbindungslinie == null || !_verbindungslinie.Value || bisHoehe <= StrichMindest)
			{
				if (marke.Strich.enabled)
				{
					marke.Strich.enabled = false;
				}
				return;
			}

			// The dot sprite is not one unit big but as
			// big as Unity computes it from pixels per unit.
			// So divide by its real size instead of assuming a
			// fixed value.
			float basis = ((_punktBild != null) ? _punktBild.bounds.size.y : 0.01f);
			if (basis <= 1E-06f)
			{
				basis = 0.01f;
			}

			marke.Strich.transform.localPosition = new Vector3(0f, bisHoehe * 0.5f, 0f);
			marke.Strich.transform.localScale = new Vector3(StrichBreite / basis, bisHoehe / basis, 1f);
			if (!marke.Strich.enabled)
			{
				marke.Strich.enabled = true;
			}
		}

		/// <summary>Measures which area the text occupies on screen
		/// (viewport coordinates 0 to 1), and along the way returns the
		/// conversion factor from viewport height to local units -
		/// we need it to turn the found slot back into an
		/// offset of the object.</summary>
		private static bool SchriftFlaeche(Camera kamera, Transform blick, TextMeshPro schrift,
			out Rect flaeche, out float lokalProSicht)
		{
			flaeche = default(Rect);
			lokalProSicht = 0f;

			Bounds mass = schrift.textBounds;
			float skala = schrift.transform.lossyScale.y;
			if (mass.extents.y <= 0f || skala <= 0f)
			{
				return false;
			}

			Vector3 mitte = schrift.transform.TransformPoint(mass.center);
			Vector3 sichtMitte = kamera.WorldToViewportPoint(mitte);
			if (sichtMitte.z <= 0f)
			{
				return false;   // behind the camera
			}
			// Off screen to the side or above/below: likewise not
			// visible. Without this a zone to your left took one of the
			// name slots although its text was never to be seen.
			if (sichtMitte.x < -0.1f || sichtMitte.x > 1.1f || sichtMitte.y < -0.1f || sichtMitte.y > 1.1f)
			{
				return false;
			}

			// Measure half height and width along the camera axes. The
			// marker object is turned to the image plane, so its
			// axes match those of the camera.
			float halbHoheWelt = mass.extents.y * skala;
			float halbBreitWelt = mass.extents.x * skala;
			Vector3 sichtOben = kamera.WorldToViewportPoint(mitte + blick.up * halbHoheWelt);
			Vector3 sichtRechts = kamera.WorldToViewportPoint(mitte + blick.right * halbBreitWelt);

			float halbHoch = Mathf.Abs(sichtOben.y - sichtMitte.y);
			float halbBreit = Mathf.Abs(sichtRechts.x - sichtMitte.x);
			if (halbHoch < 1E-05f)
			{
				return false;
			}

			flaeche = new Rect(sichtMitte.x - halbBreit, sichtMitte.y - halbHoch,
				halbBreit * 2f, halbHoch * 2f);
			// Viewport height -> local units: the half height corresponds to
			// halbHoch in the image and to mass.extents.y in local space.
			lokalProSicht = mass.extents.y / halbHoch;
			return true;
		}

		private bool Ueberlappt(Rect flaeche)
		{
			for (int i = 0; i < _weltBelegt.Count; i++)
			{
				if (flaeche.Overlaps(_weltBelegt[i]))
				{
					return true;
				}
			}
			return false;
		}

		private void WeltmarkenAufraeumen()
		{
			for (int i = 0; i < _weltVorrat.Count; i++)
			{
				if (_weltVorrat[i].Objekt != null)
				{
					Object.Destroy(_weltVorrat[i].Objekt);
				}
			}
			_weltVorrat.Clear();
			if (_weltWurzel != null)
			{
				Object.Destroy(_weltWurzel);
				_weltWurzel = null;
			}
			if (_punktStoff != null)
			{
				Object.Destroy(_punktStoff);
				_punktStoff = null;
			}
			MarkenKameraAufraeumen();
		}
	}
}
