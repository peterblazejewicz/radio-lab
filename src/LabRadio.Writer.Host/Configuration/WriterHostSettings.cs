// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Writer.Host.Configuration;

/// <summary>The network settings of the writer host. Failures name the key, never the value.</summary>
internal sealed class WriterHostSettings
{
    /// <summary>Configuration key of the list of addresses to listen on besides loopback; optional.</summary>
    public const string BindAddressesKey = "LabRadio:WriterHost:BindAddresses";

    /// <summary>Gets the base URL written into the agent card.</summary>
    public Uri PublicBaseUrl { get; private set; } = null!;

    /// <summary>Gets the addresses to listen on besides loopback; empty when the list is unset.</summary>
    public IReadOnlyList<IPAddress> BindAddresses { get; private set; } = [];

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        if (SettingParser.TryHttpOrHttpsUrl(configuration[HostSettings.PublicBaseUrlKey], out Uri? url)
            && SettingParser.HasNoPath(url)
            && SettingParser.HasNoQueryFragmentOrUserInfo(url))
        {
            this.PublicBaseUrl = url;
        }
        else
        {
            failures.Add($"{HostSettings.PublicBaseUrlKey} is missing or not an absolute http or https URL without a path, query, fragment or user information.");
        }

        this.BindAddresses = BindAddressList.Read(configuration, BindAddressesKey, failures);
        return failures;
    }
}

/// <summary>Registers and validates the settings of the writer host.</summary>
internal static class WriterHostSettingsExtensions
{
    /// <summary>Binds <see cref="WriterHostSettings"/> and <see cref="ModelSettings"/> and validates them on start; a failure names the keys only.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The builder.</returns>
    public static WebApplicationBuilder AddWriterHostSettings(this WebApplicationBuilder builder)
    {
        AddSettings<WriterHostSettings>(builder.Services, (settings, configuration) => settings.Populate(configuration));
        AddSettings<ModelSettings>(builder.Services, (settings, configuration) => settings.Populate(configuration));
        return builder;
    }

    private static void AddSettings<TSettings>(IServiceCollection services, Func<TSettings, IConfiguration, List<string>> populate)
        where TSettings : class, new()
    {
        services.AddOptions<TSettings>()
            .Configure<IConfiguration>((settings, configuration) => populate(settings, configuration))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<TSettings>>(sp => new Validator<TSettings>(sp.GetRequiredService<IConfiguration>(), populate));
    }

    private sealed class Validator<TSettings>(IConfiguration configuration, Func<TSettings, IConfiguration, List<string>> populate) : IValidateOptions<TSettings>
        where TSettings : class, new()
    {
        public ValidateOptionsResult Validate(string? name, TSettings options)
        {
            List<string> failures = populate(new TSettings(), configuration);
            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }
}
