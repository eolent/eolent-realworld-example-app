using System;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Data;
using Eolent.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Infrastructure;

namespace RealWorld.Conduit.Api;

/// <summary>
/// The Conduit module. Add it with <c>builder.AddModule(new ConduitModule())</c>. It registers its model, its stores and use cases, and the application's <see cref="IGrantStore"/> (every account holds
/// the member set, a moderator also the moderator set). Map the native operations with <c>MapEolentConduit()</c> and the RealWorld surface with <c>MapRealWorld()</c>; the host supplies
/// <see cref="IAccessTokens"/> (it owns the signing key).
/// </summary>
public sealed class ConduitModule : EolentModule
{
    /// <inheritdoc />
    public override void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IDataErrors, DataErrors>();
        services.TryAddScoped<IConflictRetry, KernelConflictRetry>();
        services.TryAddScoped<CurrentAccount>();
        services.TryAddScoped<IConduitReader, ConduitReader>();
        services.Replace(ServiceDescriptor.Scoped<IGrantStore, ConduitGrantStore>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, AccountModel>());
        services.TryAddScoped<IAccountStore, EfAccountStore>();
        services.TryAddScoped<AccountService>();
        services.TryAddScoped<IAccountLookup>(static provider => provider.GetRequiredService<AccountService>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, ArticleModel>());
        services.TryAddScoped<IArticleStore, EfArticleStore>();
        services.TryAddScoped<ArticleService>();
        services.TryAddScoped<IArticleLookup>(static provider => provider.GetRequiredService<ArticleService>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, CommentModel>());
        services.TryAddScoped<ICommentStore, EfCommentStore>();
        services.TryAddScoped<CommentService>();
        services.TryAddScoped<ICommentLookup>(static provider => provider.GetRequiredService<CommentService>());
    }
}
