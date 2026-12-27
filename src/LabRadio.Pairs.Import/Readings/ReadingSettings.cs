// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Pairs.Import.Configuration;
using LabRadio.Shared.Configuration;
using Microsoft.Extensions.Configuration;

namespace LabRadio.Pairs.Import.Readings;

/// <summary>The settings of the readings command, all required; the state root is that of the import. Failures name the key, never the value.</summary>
internal sealed class ReadingSettings
{
    /// <summary>Configuration key of the folder with the dictionary of the analyser.</summary>
    public const string DictionaryPathKey = "LabRadio:Readings:DictionaryPath";

    /// <summary>Configuration key of the base URL of the model server that judges the readings.</summary>
    public const string JudgeUrlKey = "LabRadio:Readings:JudgeUrl";

    /// <summary>Configuration key of the model name that the server reports.</summary>
    public const string JudgeModelKey = "LabRadio:Readings:JudgeModel";

    /// <summary>Configuration key of the timeout of one request to the model server.</summary>
    public const string JudgeTimeoutKey = "LabRadio:Readings:JudgeTimeout";

    /// <summary>The file of the dictionary that holds its words.</summary>
    public const string WordsFile = "sys.dic";

    /// <summary>The file of the dictionary that holds its licence text.</summary>
    public const string NoticeFile = "COPYING";

    private static readonly string[] s_dictionaryFiles = [WordsFile, "matrix.bin", "char.bin", "unk.dic", NoticeFile];
    private static readonly TimeSpan s_minJudgeTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxJudgeTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Gets the absolute path of the existing, writable import state root.</summary>
    public string StateRoot { get; private set; } = string.Empty;

    /// <summary>Gets the absolute path of the folder with the five files of the dictionary.</summary>
    public string DictionaryPath { get; private set; } = string.Empty;

    /// <summary>Gets the base URL of the model server: a loopback host, no path, query, fragment or user information.</summary>
    public Uri JudgeUrl { get; private set; } = null!;

    /// <summary>Gets the model name that the server reports.</summary>
    public string JudgeModel { get; private set; } = string.Empty;

    /// <summary>Gets the timeout of one request to the model server (1 to 120 s).</summary>
    public TimeSpan JudgeTimeout { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    public List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];
        string? root = configuration[ImportSettings.StateRootKey];
        if (SettingParser.IsWritableFolder(root))
        {
            this.StateRoot = root;
        }
        else
        {
            failures.Add($"{ImportSettings.StateRootKey} is missing or not the absolute path of an existing, writable folder.");
        }

        string? dictionary = configuration[DictionaryPathKey];
        if (SettingParser.IsExistingFolder(dictionary) && s_dictionaryFiles.All(file => File.Exists(Path.Combine(dictionary, file))))
        {
            this.DictionaryPath = dictionary;
        }
        else
        {
            failures.Add($"{DictionaryPathKey} is missing or not the absolute path of a folder with {string.Join(", ", s_dictionaryFiles)}.");
        }

        if (SettingParser.TryLoopbackBaseUrl(configuration[JudgeUrlKey], out Uri? judge))
        {
            this.JudgeUrl = judge;
        }
        else
        {
            failures.Add($"{JudgeUrlKey} is missing or not an http or https URL of a loopback host without path, query, fragment or user information.");
        }

        string? model = configuration[JudgeModelKey];
        if (!string.IsNullOrWhiteSpace(model))
        {
            this.JudgeModel = model;
        }
        else
        {
            failures.Add($"{JudgeModelKey} is missing or empty.");
        }

        this.JudgeTimeout = SettingParser.ReadDuration(configuration, JudgeTimeoutKey, s_minJudgeTimeout, s_maxJudgeTimeout, failures) ?? default;

        return failures;
    }
}
