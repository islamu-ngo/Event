using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Explore.Application.Responses;

namespace ApplicationUnitTests.Responses;

public sealed partial class BaseCommandResponseContractTests
{
    private static JsonObject ResponseJson(object id, params (string Name, object? Value)[] payload)
    {
        var json = new JsonObject
        {
            ["id"] = JsonSerializer.SerializeToNode(id, id.GetType(), JsonOptions),
            ["success"] = true,
            ["message"] = "result.created",
            ["errors"] = null,
            ["failureCode"] = null,
            ["quotaExceeded"] = null,
        };

        foreach ((string name, object? value) in payload)
        {
            json[name] = JsonSerializer.SerializeToNode(value, value?.GetType() ?? typeof(object), JsonOptions);
        }

        return json;
    }

    /// <summary>Finds derived payload properties without confusing inherited envelope state with response-specific data.</summary>
    private static PropertyInfo[] ResponsePayloadProperties(Type responseType, bool includeJsonIgnored = false) =>
        responseType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.DeclaringType is not null
                && !DerivesFromBaseCommandResponse(property.DeclaringType)
                ? false
                : property.DeclaringType is not null
                    && !(property.DeclaringType.IsGenericType
                        && property.DeclaringType.GetGenericTypeDefinition() == typeof(BaseCommandResponse<>)))
            .Where(property => includeJsonIgnored
                || property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always)
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();

    private static string JsonName(PropertyInfo property) =>
        property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
        ?? JsonOptions.PropertyNamingPolicy!.ConvertName(property.Name);

    private static JsonObject Serialize(object response) =>
        JsonSerializer.SerializeToNode(response, response.GetType(), JsonOptions)!.AsObject();

    private static JsonObject Serialize(object response, JsonTypeInfo typeInfo) =>
        JsonNode.Parse(JsonSerializer.Serialize(response, typeInfo))!.AsObject();

    private static string[] ReadErrors(JsonObject json) =>
        json["errors"]!.AsArray().Select(error => error!.GetValue<string>()).ToArray();

    private static void RemoveNullObjectProperties(JsonNode? node)
    {
        if (node is JsonObject jsonObject)
        {
            foreach (string propertyName in jsonObject
                .Where(property => property.Value is null)
                .Select(property => property.Key)
                .ToArray())
            {
                jsonObject.Remove(propertyName);
            }

            foreach (JsonNode? child in jsonObject.Select(property => property.Value))
            {
                RemoveNullObjectProperties(child);
            }
        }
        else if (node is JsonArray jsonArray)
        {
            foreach (JsonNode? child in jsonArray)
            {
                RemoveNullObjectProperties(child);
            }
        }
    }

    private static bool DerivesFromBaseCommandResponse(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(BaseCommandResponse<>))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRecord(Type type) =>
        type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) is not null;

    private static bool ReadIsSuccess(object response)
    {
        PropertyInfo? property = response.GetType().GetProperty("IsSuccess", BindingFlags.Public | BindingFlags.Instance);
        if (property is null)
        {
            throw new MissingMemberException(response.GetType().FullName, "IsSuccess");
        }

        return (bool)property.GetValue(response)!;
    }

    private static Type ResponseKeyType(Type responseType)
    {
        for (Type? current = responseType; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(BaseCommandResponse<>))
            {
                return current.GetGenericArguments()[0];
            }
        }

        throw new InvalidOperationException($"{responseType.FullName} is not a command response.");
    }

    private static ParameterContract[] FailureParameterContracts(Type keyType) =>
    [
        new ParameterContract(
            "failure",
            typeof(BaseCommandResponse<>).MakeGenericType(keyType),
            HasDefaultValue: false),
    ];

    private static object? SafeDefault(Type type) =>
        type.IsValueType ? Activator.CreateInstance(type) : null;

    private static ParameterContract Required<T>(string name) =>
        new(name, typeof(T), HasDefaultValue: false);

    private static ParameterContract Optional<T>(string name) =>
        new(name, typeof(T), HasDefaultValue: true);

    private static async Task AssertFactoryParameters(
        MethodInfo factory,
        IReadOnlyList<ParameterContract> expected)
    {
        ParameterInfo[] actual = factory.GetParameters();
        await Assert.That(actual.Length).IsEqualTo(expected.Count);

        for (var index = 0; index < expected.Count; index++)
        {
            await Assert.That(actual[index].Name).IsEqualTo(expected[index].Name);
            await Assert.That(actual[index].ParameterType).IsEqualTo(expected[index].Type);
            await Assert.That(actual[index].HasDefaultValue).IsEqualTo(expected[index].HasDefaultValue);
        }
    }

    private static async Task AssertQuotaJson(JsonObject details)
    {
        await Assert.That(details["quotaKey"]!.GetValue<string>()).IsEqualTo("fixture.quota");
        await Assert.That(details["limit"]!.GetValue<int>()).IsEqualTo(5);
        await Assert.That(details["actual"]!.GetValue<int>()).IsEqualTo(5);
        await Assert.That(details["attempted"]!.GetValue<int>()).IsEqualTo(6);
        await Assert.That(details["scope"]!.GetValue<string>()).IsEqualTo("fixture.scope");
        await Assert.That(details.ContainsKey("tenantId")).IsFalse();
    }

    private static Dictionary<string, object?> Facts(params (string Name, object? Value)[] values) =>
        values.ToDictionary(value => value.Name, value => value.Value, StringComparer.OrdinalIgnoreCase);

    private static object InvokeFactory(
        Type responseType,
        string factoryName,
        IReadOnlyDictionary<string, object?> facts) =>
        InvokeFactory(RequireFactory(responseType, factoryName), facts);

    private static Type? FindFactoryCompanion() =>
        typeof(BaseCommandResponse<>).Assembly.GetType(
            "Explore.Application.Responses.BaseCommandResponse",
            throwOnError: false,
            ignoreCase: false);

    private static MethodInfo RequireFactory(Type responseType, string factoryName, bool declaredOnly = false)
    {
        if (responseType.IsGenericType
            && responseType.GetGenericTypeDefinition() == typeof(BaseCommandResponse<>))
        {
            return RequireGenericCompanionFactory(responseType, factoryName);
        }

        BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        if (declaredOnly)
        {
            flags |= BindingFlags.DeclaredOnly;
        }

        MethodInfo[] factories = responseType.GetMethods(flags)
            .Where(method => method.Name == factoryName && method.ReturnType == responseType)
            .ToArray();
        if (factories.Length != 1)
        {
            throw new MissingMethodException(
                responseType.FullName,
                $"public static {responseType.Name} {factoryName}(...) factory (found {factories.Length})");
        }

        return factories[0];
    }

    private static MethodInfo RequireGenericCompanionFactory(Type responseType, string factoryName)
    {
        Type? companionType = FindFactoryCompanion();
        if (companionType is null)
        {
            throw new TypeLoadException(
                "The non-generic Explore.Application.Responses.BaseCommandResponse factory companion is missing.");
        }

        Type keyType = responseType.GetGenericArguments()[0];
        MethodInfo[] factories = companionType
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.Name == factoryName
                && method.IsGenericMethodDefinition
                && method.GetGenericArguments().Length == 1)
            .Select(method => method.MakeGenericMethod(keyType))
            .Where(method => method.ReturnType == responseType)
            .ToArray();
        if (factories.Length != 1)
        {
            throw new MissingMethodException(
                companionType.FullName,
                $"public static BaseCommandResponse<{keyType.Name}> {factoryName}<{keyType.Name}>(...) factory (found {factories.Length})");
        }

        return factories[0];
    }

    private static object InvokeFactory(MethodInfo factory, IReadOnlyDictionary<string, object?> facts)
    {
        ParameterInfo[] parameters = factory.GetParameters();
        string[] ignoredFacts = facts.Keys
            .Where(fact => parameters.All(parameter => !string.Equals(parameter.Name, fact, StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (ignoredFacts.Length > 0)
        {
            throw new InvalidOperationException(
                $"Factory {factory.DeclaringType!.FullName}.{factory.Name} ignored facts: {string.Join(", ", ignoredFacts)}.");
        }

        object?[] arguments = parameters.Select(parameter =>
        {
            if (facts.TryGetValue(parameter.Name!, out object? value))
            {
                return value;
            }

            if (parameter.HasDefaultValue)
            {
                return parameter.DefaultValue;
            }

            throw new InvalidOperationException(
                $"Factory {factory.DeclaringType!.FullName}.{factory.Name} is missing required fact '{parameter.Name}'.");
        }).ToArray();

        try
        {
            return factory.Invoke(null, arguments)!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private sealed record ParameterContract(string Name, Type Type, bool HasDefaultValue);
    private sealed record FactorySignature(string Name, IReadOnlyList<ParameterContract> Parameters);
    private sealed record DerivedWireScenario(
        Type ResponseType,
        JsonObject ExpectedJson,
        IReadOnlyList<string> ExpectedPayloadJsonNames);
    private sealed record DerivedFactoryScenario(
        Type ResponseType,
        IReadOnlyDictionary<string, object?> Facts,
        IReadOnlyList<(string PropertyName, object? Expected)> ExpectedProperties);
}
