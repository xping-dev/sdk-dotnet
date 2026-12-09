/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xping.Sdk.Core.Configuration;
using Xping.Session.Models;
using Xping.Session.Store;

namespace Xping.Sdk.Core.Services.Sessions;

/// <summary>
/// Where the orchestrator writes its session: the local store, behind a seam tests replace.
/// </summary>
internal interface ISessionStore
{
    /// <summary>Gets the store root, or <see langword="null"/> when there is no usable store.</summary>
    string? StorePath { get; }

    /// <summary>Writes the session. Never throws for a storage problem.</summary>
    /// <param name="session">The session.</param>
    /// <returns><see langword="true"/> when it was written.</returns>
    bool Write(TestSession session);
}

/// <summary>
/// Opens the store for a test host, once its test binary is known (Spec 061 §7).
/// </summary>
internal interface ISessionStoreOpener
{
    /// <summary>Opens the store found from <paramref name="startDirectory"/>.</summary>
    /// <param name="startDirectory">The test binary's folder, or <see langword="null"/> when it is not known.</param>
    /// <returns>The store. Never throws for a storage problem.</returns>
    ISessionStore Open(string? startDirectory);
}

/// <summary>
/// Opens <see cref="LocalSessionStore"/> with the configured store, which already carries
/// <see cref="LocalSessionStore.StoreVariable"/> when it is set.
/// </summary>
internal sealed class LocalSessionStoreOpener(IOptions<XpingConfiguration> options, ILoggerFactory loggers) : ISessionStoreOpener
{
    public ISessionStore Open(string? startDirectory) =>
        new Store(LocalSessionStore.Open(
            loggers.CreateLogger<LocalSessionStore>(), startDirectory, options.Value.LocalStorePath));

    private sealed class Store(LocalSessionStore store) : ISessionStore
    {
        public string? StorePath => store.StorePath;

        public bool Write(TestSession session) => store.Write(session);
    }
}
