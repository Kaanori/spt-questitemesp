// ---------------------------------------------------------------
//  The settings had German names before version 3.0.0. Values saved under the
//  old names are carried over once, so nobody has to set them again.
// ---------------------------------------------------------------
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace QuestItemESP
{
	internal static class SettingsMigration
	{
		internal static void Run(ConfigFile config, ManualLogSource log, params (string Section, string Key, ConfigEntryBase Target)[] rows)
		{
			try
			{
				// BepInEx keeps values without a matching setting in this private table.
				var orphaned = AccessTools.Property(typeof(ConfigFile), "OrphanedEntries")
					?.GetValue(config) as Dictionary<ConfigDefinition, string>;
				if (orphaned == null || orphaned.Count == 0)
					return;
				var count = 0;
				foreach (var row in rows)
				{
					var old = new ConfigDefinition(row.Section, row.Key);
					if (row.Target == null || !orphaned.TryGetValue(old, out var value))
						continue;
					orphaned.Remove(old);
					// The old German default text is not a choice of the user.
					if (value == "(spaeter)")
						continue;
					row.Target.SetSerializedValue(value);
					count++;
				}
				if (count == 0)
					return;
				config.Save();
				log.LogInfo($"Carried over {count} settings from their former German names.");
			}
			catch (Exception e)
			{
				log.LogWarning("Could not carry over the old settings: " + e.Message);
			}
		}
	}
}
