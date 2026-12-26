using System.Reflection;

using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Infrastructure.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Authorization;

/// <summary>
/// Проверяет архитектурные инварианты системной авторизации Identity через метаданные типов и реальную регистрацию DI.
/// </summary>
/// <remarks>
/// Сканирование сборки автоматически обнаруживает новые команды и запросы без явного правила доступа,<br/>
/// а не только перечисленные в задаче пять сценариев. Дополнительно фиксируются точные политики текущих сценариев,<br/>
/// границы BuildingBlocks и отсутствие публичной регистрации бизнес-обработчиков в обход конвейера.
/// </remarks>
public sealed class IdentityAuthorizationArchitectureTests
{
    private const string UnusedConnectionString =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1";

    /// <summary>
    /// Проверяет, что каждая конкретная команда и каждый запрос Identity объявляют валидное правило авторизации.
    /// </summary>
    [Fact]
    public void AllCqrsRequests_HaveValidExplicitAuthorizationPolicy()
    {
        // Собираем все конкретные классы запросов из production-сборки, а не только известный список.
        Type[] requests = FindCqrsRequestTypes();
        Assert.NotEmpty(requests);

        // Resolver обязан построить политику для каждого типа; отсутствие атрибута или конфликт дают ошибку.
        foreach (Type requestType in requests)
        {
            AuthorizationPolicy policy = AuthorizationPolicyResolver.Default.Resolve(requestType);
            Assert.NotNull(policy);
        }

        // Дополнительно фиксируем согласованные политики пяти существующих сценариев.
        Assert.True(AuthorizationPolicyResolver.Default.Resolve<SetupCommand>().IsAnonymous);
        Assert.True(AuthorizationPolicyResolver.Default.Resolve<RegisterCommand>().IsAnonymous);
        Assert.True(AuthorizationPolicyResolver.Default.Resolve<LoginCommand>().IsAnonymous);

        AuthorizationPolicy currentUserPolicy =
            AuthorizationPolicyResolver.Default.Resolve<GetCurrentUserQuery>();
        Assert.False(currentUserPolicy.IsAnonymous);
        Assert.True(currentUserPolicy.RequiresAuthentication);
        Assert.Empty(currentUserPolicy.RequiredPermissions);

        AuthorizationPolicy createUserPolicy =
            AuthorizationPolicyResolver.Default.Resolve<CreateUserCommand>();
        Assert.False(createUserPolicy.IsAnonymous);
        Assert.True(createUserPolicy.RequiresAuthentication);
        Assert.Equal([IdentityPermissions.Users.Create], createUserPolicy.RequiredPermissions);

        // Новые команды допустимы только с явным атрибутом; пять текущих типов обязаны присутствовать в скане.
        Assert.Contains(typeof(SetupCommand), requests);
        Assert.Contains(typeof(RegisterCommand), requests);
        Assert.Contains(typeof(LoginCommand), requests);
        Assert.Contains(typeof(GetCurrentUserQuery), requests);
        Assert.Contains(typeof(CreateUserCommand), requests);
    }

    /// <summary>
    /// Проверяет, что Application не использует атрибуты ASP.NET Core Authorization для метаданных доступа.
    /// </summary>
    [Fact]
    public void ApplicationMetadata_DoesNotReferenceAspNetCoreAuthorizationAttributes()
    {
        // Осматриваем все типы Application-слоя, чтобы поймать посторонние атрибуты и вне известных пяти команд.
        Assembly identityAssembly = typeof(CreateUserCommand).Assembly;
        Type[] applicationTypes = identityAssembly.GetTypes()
            .Where(type => type.Namespace?.StartsWith("Anonymizer.Identity.Application", StringComparison.Ordinal) == true)
            .ToArray();
        Assert.NotEmpty(applicationTypes);

        foreach (Type applicationType in applicationTypes)
        {
            // GetCustomAttributesData не создаёт экземпляры атрибутов и показывает фактическую сборку метаданных.
            foreach (CustomAttributeData attribute in applicationType.GetCustomAttributesData())
            {
                string? attributeNamespace = attribute.AttributeType.Namespace;
                Assert.False(
                    attributeNamespace?.StartsWith("Microsoft.AspNetCore.Authorization", StringComparison.Ordinal) == true,
                    $"Тип {applicationType.FullName} использует ASP.NET Core атрибут {attribute.AttributeType.FullName}.");
            }
        }
    }

    /// <summary>
    /// Проверяет, что BuildingBlocks не зависит от Identity, других бизнес-модулей, EF Core и ASP.NET Core.
    /// </summary>
    [Fact]
    public void BuildingBlocksAuthorization_DoesNotReferenceModulesInfrastructureOrAspNetCore()
    {
        // Проверяем фактические ссылки сборки, в которой объявлены авторизация и контракт конвейера.
        Assembly buildingBlocks = typeof(IPermissionChecker).Assembly;
        Assert.Equal(buildingBlocks, typeof(AuthorizationDecorator<,>).Assembly);
        Assert.Equal(buildingBlocks, typeof(PipelineError).Assembly);

        AssemblyName[] references = buildingBlocks.GetReferencedAssemblies();
        Assert.DoesNotContain(
            references,
            reference => reference.Name?.StartsWith("Anonymizer.", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(
            references,
            reference => reference.Name?.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(
            references,
            reference => reference.Name?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(
            references,
            reference => reference.Name?.StartsWith("Npgsql", StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// Проверяет, что реальная регистрация модуля публикует только защищённые конвейеры и скрывает обработчики.
    /// </summary>
    [Fact]
    public void AddIdentityModule_PublishesOnlyUnifiedPipelinesAndNoDirectHandlers()
    {
        // Регистрируем модуль без подключения к PostgreSQL: анализ идёт по дескрипторам и графу DI.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);

        (Type Request, Type Result)[] requests =
        [
            (typeof(SetupCommand), typeof(SetupResult)),
            (typeof(RegisterCommand), typeof(RegisterResult)),
            (typeof(LoginCommand), typeof(LoginResult)),
            (typeof(GetCurrentUserQuery), typeof(GetCurrentUserResult)),
            (typeof(CreateUserCommand), typeof(CreateUserResult))
        ];

        for (int index = 0; index < requests.Length; index++)
        {
            (Type request, Type result) = requests[index];

            // Публичный контракт ровно один, scoped и с общим внешним Result<TResult, PipelineError>.
            Type pipelineType = typeof(IPipeline<,>).MakeGenericType(request, typeof(Result<,>).MakeGenericType(result, typeof(PipelineError)));
            ServiceDescriptor[] pipelineDescriptors = services
                .Where(descriptor => descriptor.ServiceType == pipelineType)
                .ToArray();
            ServiceDescriptor pipelineDescriptor = Assert.Single(pipelineDescriptors);
            Assert.Equal(ServiceLifetime.Scoped, pipelineDescriptor.Lifetime);

            // Старые внешние контракты не должны оставаться зарегистрированными одновременно с новым.
            Type legacyValidationType = typeof(IPipeline<,>).MakeGenericType(
                request,
                typeof(Result<,>).MakeGenericType(result, typeof(ValidationFailed)));
            Type legacyDirectType = typeof(IPipeline<,>).MakeGenericType(request, result);
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == legacyValidationType);
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == legacyDirectType);
        }

        // Бизнес-обработчики доступны только keyed-фабрикам; незаkeyed регистраций и публичных сервисов нет.
        ServiceDescriptor[] directHandlers = services
            .Where(descriptor => !descriptor.IsKeyedService && IsCqrsHandlerContract(descriptor.ServiceType))
            .ToArray();
        Assert.Empty(directHandlers);

        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using IServiceScope scope = provider.CreateScope();
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<CreateUserCommand, CreateUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<CreateUserCommandHandler>());
        Assert.Null(scope.ServiceProvider.GetService<GetCurrentUserQueryHandler>());
    }

    /// <summary>
    /// Проверяет, что бизнес-результаты Identity не содержат технические ошибки конвейера.
    /// </summary>
    [Fact]
    public void BusinessResults_RemainSeparateFromPipelineError()
    {
        // Точные технические типы принадлежат BuildingBlocks и не подменяют бизнес-результаты сценариев.
        Assembly buildingBlocks = typeof(PipelineError).Assembly;
        Assembly identity = typeof(SetupCommand).Assembly;
        Assert.Equal(buildingBlocks, typeof(ValidationFailed).Assembly);
        Assert.Equal(buildingBlocks, typeof(Unauthenticated).Assembly);
        Assert.Equal(buildingBlocks, typeof(Forbidden).Assembly);

        // Ни один TResult не равен технической ошибке конвейера; вложенный TError Result<T, TError> тоже проверяется.
        Type[] requests = FindCqrsRequestTypes();
        foreach (Type requestType in requests)
        {
            Type resultType = FindBusinessResultType(requestType);
            Assert.NotEqual(typeof(ValidationFailed), resultType);
            Assert.NotEqual(typeof(PipelineError), resultType);
            Assert.NotEqual(typeof(Unauthenticated), resultType);
            Assert.NotEqual(typeof(Forbidden), resultType);

            // Если бизнес-результат сам является Result<T, TError>, технические ошибки конвейера недопустимы в TError.
            if (resultType.IsGenericType && resultType.GetGenericTypeDefinition() == typeof(Result<,>))
            {
                Type errorType = resultType.GetGenericArguments()[1];
                Assert.NotEqual(typeof(ValidationFailed), errorType);
                Assert.NotEqual(typeof(PipelineError), errorType);
                Assert.NotEqual(typeof(Unauthenticated), errorType);
                Assert.NotEqual(typeof(Forbidden), errorType);
            }
        }

        // В production-сборке Identity нет собственной копии ValidationFailed или FieldError.
        Assert.DoesNotContain(
            identity.GetTypes(),
            type => type.Namespace?.StartsWith("Anonymizer.Identity", StringComparison.Ordinal) == true
                && type.Name is nameof(ValidationFailed) or "FieldError");
    }

    /// <summary>
    /// Находит все конкретные классы production-сборки Identity, реализующие маркер команды или запроса.
    /// </summary>
    /// <returns>Массив типов внешних CQRS-запросов для архитектурных проверок.</returns>
    private static Type[] FindCqrsRequestTypes()
    {
        // Сканируем только production-сборку Identity и отбрасываем абстракции, интерфейсы и открытые generic-типы.
        return typeof(SetupCommand).Assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters)
            .Where(type => type.GetInterfaces().Any(IsCqrsMarker))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Определяет, является ли интерфейс маркером <see cref="ICommand{TResult}"/> или <see cref="IQuery{TResult}"/>.
    /// </summary>
    /// <param name="contract">Интерфейс, реализованный проверяемым типом.</param>
    /// <returns><see langword="true"/> для закрытого маркера команды или запроса.</returns>
    private static bool IsCqrsMarker(Type contract)
    {
        // Проверяем только закрытые generic-интерфейсы с определениями CQRS-маркеров.
        if (!contract.IsGenericType)
        {
            return false;
        }

        // Сравниваем определение с обоими маркерами, не принимая посторонние generic-интерфейсы.
        Type definition = contract.GetGenericTypeDefinition();
        return definition == typeof(ICommand<>) || definition == typeof(IQuery<>);
    }

    /// <summary>
    /// Проверяет, является ли тип сервиса закрытым контрактом бизнес-обработчика CQRS.
    /// </summary>
    /// <param name="serviceType">Тип сервиса из дескриптора DI.</param>
    /// <returns><see langword="true"/> для <see cref="ICommandHandler{TCommand, TResult}"/> или <see cref="IQueryHandler{TQuery, TResult}"/>.</returns>
    private static bool IsCqrsHandlerContract(Type serviceType)
    {
        // Только generic-контракт с двумя аргументами может быть обработчиком команды или запроса.
        if (!serviceType.IsGenericType)
        {
            return false;
        }

        // Сравниваем определение ровно с двумя публичными интерфейсами обработчиков.
        Type definition = serviceType.GetGenericTypeDefinition();
        return definition == typeof(ICommandHandler<,>) || definition == typeof(IQueryHandler<,>);
    }

    /// <summary>
    /// Возвращает тип бизнес-результата из реализованного маркера команды или запроса.
    /// </summary>
    /// <param name="requestType">Конкретный тип CQRS-команды или запроса.</param>
    /// <returns>Тип <c>TResult</c> из <see cref="ICommand{TResult}"/> или <see cref="IQuery{TResult}"/>.</returns>
    private static Type FindBusinessResultType(Type requestType)
    {
        // Берём единственный маркер: внешний запрос не может одновременно быть командой и запросом разных результатов.
        Type marker = Assert.Single(requestType.GetInterfaces(), IsCqrsMarker);
        return marker.GetGenericArguments()[0];
    }
}
