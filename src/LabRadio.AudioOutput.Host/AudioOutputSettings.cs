// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.AudioOutput.Host;

/// <summary>The settings of the audio output agent. Failures name the key, never the value.</summary>
internal sealed class AudioOutputSettings
{
    /// <summary>Configuration key of the token that opens the agent.</summary>
    public const string TokenKey = Section + "Token";

    /// <summary>Configuration key of the listen port.</summary>
    public const string PortKey = Section + "Port";

    /// <summary>Configuration key of the list of addresses to listen on besides loopback; optional.</summary>
    public const string BindAddressesKey = Section + "BindAddresses";

    /// <summary>Configuration key of the node name of the sink.</summary>
    public const string SinkKey = Section + "Sink";

    /// <summary>Configuration key of the time zone of <see cref="UnmuteTimeKey"/>.</summary>
    public const string TimeZoneKey = Section + "TimeZone";

    /// <summary>Configuration key of the local time that ends a mute.</summary>
    public const string UnmuteTimeKey = Section + "UnmuteTime";

    /// <summary>Configuration key of the time that one call may take.</summary>
    public const string CallTimeoutKey = Section + "CallTimeout";

    /// <summary>Configuration key of the folder of the state file.</summary>
    public const string StateFolderKey = Section + "StateFolder";

    private const string Section = "LabRadio:AudioOutput:";

    private static readonly TimeSpan s_minCallTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxCallTimeout = TimeSpan.FromSeconds(9);

    /// <summary>Gets the token (at least 32 characters; secret).</summary>
    public string Token { get; private set; } = string.Empty;

    /// <summary>Gets the listen port (1024-65535).</summary>
    public int Port { get; private set; }

    /// <summary>Gets the addresses to listen on besides loopback; empty when the list is unset.</summary>
    public IReadOnlyList<IPAddress> BindAddresses { get; private set; } = [];

    /// <summary>Gets the node name of the sink.</summary>
    public string Sink { get; private set; } = string.Empty;

    /// <summary>Gets the time zone of <see cref="UnmuteTime"/>.</summary>
    public TimeZoneInfo TimeZone { get; private set; } = TimeZoneInfo.Utc;

    /// <summary>Gets the local time that ends a mute.</summary>
    public TimeOnly UnmuteTime { get; private set; }

    /// <summary>Gets the time that one call may take: its wait for an earlier one and all its commands.</summary>
    public TimeSpan CallTimeout { get; private set; }

    /// <summary>Gets the absolute, existing, writable folder of the state file.</summary>
    public string StateFolder { get; private set; } = string.Empty;

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];
        string? agentToken = SettingParser.ReadToken(configuration, TokenKey, failures);
        this.Token = agentToken ?? string.Empty;
        this.Port = HostSettings.ReadPort(configuration, PortKey, failures) ?? default;
        this.BindAddresses = BindAddressList.Read(configuration, BindAddressesKey, failures);
        HostSettings.CheckKestrelEndpoints(configuration, BindAddressesKey, PortKey, failures);
        this.Sink = SettingParser.ReadNodeName(configuration, SinkKey, failures) ?? string.Empty;
        this.TimeZone = SettingParser.ReadTimeZone(configuration, TimeZoneKey, failures) ?? TimeZoneInfo.Utc;
        this.UnmuteTime = SettingParser.ReadLocalTime(configuration, UnmuteTimeKey, failures) ?? default;
        this.CallTimeout = SettingParser.ReadDuration(configuration, CallTimeoutKey, s_minCallTimeout, s_maxCallTimeout, failures) ?? default;
        if (SettingParser.IsWritableFolder(configuration[StateFolderKey]))
        {
            this.StateFolder = configuration[StateFolderKey]!;
        }
        else
        {
            failures.Add($"{StateFolderKey} is missing or not an existing, writable, absolute folder.");
        }

        HostSettings.ReadOtlp(configuration, failures);
        return failures;
    }
}

/// <summary>Validates <see cref="AudioOutputSettings"/> at start-up; a failure names the keys only.</summary>
/// <param name="configuration">The configuration.</param>
internal sealed class AudioOutputSettingsValidator(IConfiguration configuration) : IValidateOptions<AudioOutputSettings>
{
    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, AudioOutputSettings options)
    {
        List<string> failures = new AudioOutputSettings().Populate(configuration);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
