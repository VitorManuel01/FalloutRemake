using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
	private string? RestoreGameDataDirectory()
	{
		foreach (string settings in GameDataSettingsPaths(ProjectSettings.GlobalizePath("res://")))
		{
			if (!File.Exists(settings)) continue;
			try
			{
				string? directory = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(settings))?.GetValueOrDefault("GameDataDirectory");
				if (string.IsNullOrWhiteSpace(directory)) continue;
				if (!File.Exists(Path.Combine(directory, "master.dat")) || !File.Exists(Path.Combine(directory, "critter.dat")))
				{
					GD.Print($"GAME_DATA_SETTINGS_UNAVAILABLE: {settings}; select the Fallout 2 language folder again.");
					continue;
				}
				GD.Print($"GAME_DATA_SETTINGS_OK: {settings}");
				return directory;
			}
			catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
			{
				GD.Print($"GAME_DATA_SETTINGS_UNAVAILABLE: {settings}; {error.Message}");
			}
		}
		return null;
	}

	// Ignored .local settings do not travel with a Git worktree. Reuse only the configured
	// installation of this repository's main checkout, after the worktree's own setting.
	private static IEnumerable<string> GameDataSettingsPaths(string projectDirectory)
	{
		yield return Path.Combine(projectDirectory, ".local", "preview-settings.json");
		string? sharedSettings = null;
		try
		{
			string gitFile = Path.Combine(projectDirectory, ".git");
			if (File.Exists(gitFile))
			{
				string pointer = File.ReadAllText(gitFile).Trim();
				if (pointer.StartsWith("gitdir: ", StringComparison.Ordinal))
				{
					string gitDirectory = Path.GetFullPath(pointer[8..].Trim(), projectDirectory);
					string commonFile = Path.Combine(gitDirectory, "commondir");
					if (File.Exists(commonFile))
					{
						string commonDirectory = Path.GetFullPath(File.ReadAllText(commonFile).Trim(), gitDirectory);
						string? mainCheckout = Directory.GetParent(commonDirectory)?.FullName;
						if (mainCheckout != null && File.Exists(Path.Combine(mainCheckout, "project.godot")))
							sharedSettings = Path.Combine(mainCheckout, ".local", "preview-settings.json");
					}
				}
			}
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
		{
			GD.Print($"GAME_DATA_WORKTREE_SETTINGS_UNAVAILABLE: {error.Message}");
		}
		if (sharedSettings != null) yield return sharedSettings;
	}
}
