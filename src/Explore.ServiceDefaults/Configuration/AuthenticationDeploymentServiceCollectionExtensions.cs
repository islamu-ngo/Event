using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Explore.ServiceDefaults.Configuration;

public static class AuthenticationDeploymentServiceCollectionExtensions
{
    public static IServiceCollection AddAuthenticationDeploymentOptions(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<
            IValidateOptions<AuthenticationDeploymentOptions>, AuthenticationDeploymentOptionsValidator>());
        services.AddOptions<AuthenticationDeploymentOptions>().ValidateOnStart();
        services.TryAdd(ServiceDescriptor.Singleton<IOptionsFactory<AuthenticationDeploymentOptions>, DeploymentOptionsFactory>());
        return services;
    }

    private sealed class DeploymentOptionsFactory(
        IConfiguration configuration,
        IEnumerable<IValidateOptions<AuthenticationDeploymentOptions>> validators)
        : IOptionsFactory<AuthenticationDeploymentOptions>
    {
        public AuthenticationDeploymentOptions Create(string name)
        {
            var options = AuthenticationDeploymentOptions.BindFrom(configuration);
            string[] failures = validators.Select(validator => validator.Validate(name, options))
                .Where(result => result.Failed).SelectMany(result => result.Failures ?? []).ToArray();
            if (failures.Length != 0)
                throw new OptionsValidationException(name, typeof(AuthenticationDeploymentOptions), failures);
            return options;
        }
    }
}
