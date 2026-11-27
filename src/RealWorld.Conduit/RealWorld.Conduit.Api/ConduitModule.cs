using System;
using Eolent.Kernel.Data;
using Eolent.Kernel.Modules;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace RealWorld.Conduit.Api;

/// <summary>
/// The Conduit module. Add it with <c>builder.AddModule(new ConduitModule())</c>; the application's context must be given the module's model (<c>IModuleModel</c>), which this registers.
/// Map the native operations with <c>endpoints.MapEolentConduit()</c>, the RealWorld surface with <c>endpoints.MapConduitRealWorld()</c> and its errors with <c>app.UseConduitRealWorldErrors()</c>.
/// The host supplies <see cref="IAccessTokenIssuer"/> (it owns the signing key) and registers <see cref="ConduitGrantStore"/> as the <c>IGrantStore</c>.
/// </summary>
public sealed class ConduitModule : EolentModule
{
    /// <inheritdoc />
    public override void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, AccountModel>());
        services.TryAddScoped<IAccountStore, EfAccountStore>();
        services.TryAddScoped<AccountService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, FollowModel>());
        services.TryAddScoped<IFollowStore, EfFollowStore>();
        services.TryAddScoped<ProfileService>();
        services.TryAddScoped<ConduitGrantStore>();

        // Other modules use this one only through its Contracts project (ADR 0009).
        services.TryAddScoped<IAccountLookup>(static provider => provider.GetRequiredService<AccountService>());

        // The first moderator, after the tenants bootstrap (hosted services start in the order they were registered, and the tenants module comes first).
        services.AddHostedService<ConduitBootstrap>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, ArticleModel>());
        services.TryAddScoped<IArticleStore, EfArticleStore>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, ArticleTagModel>());
        services.TryAddScoped<IArticleTagStore, EfArticleTagStore>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, FavoriteModel>());
        services.TryAddScoped<IFavoriteStore, EfFavoriteStore>();
        services.TryAddScoped<ArticleService>();
        services.TryAddScoped<IArticleLookup>(static provider => provider.GetRequiredService<ArticleService>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, CommentModel>());
        services.TryAddScoped<ICommentStore, EfCommentStore>();
        services.TryAddScoped<CommentService>();
        services.TryAddScoped<ICommentLookup>(static provider => provider.GetRequiredService<CommentService>());
    }
}
