using System.Data.Common;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

using FluentValidation;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Authorization;

/// <summary>
/// Проверяет архитектурные инварианты авторизации и границ модуля Anonymization.
/// </summary>
/// <remarks>
/// Проверки опираются на метаданные production-сборки и общий резолвер политик, а не на исходный текст.
/// Это позволяет обнаружить отсутствие атрибута доступа или появление технического типа в бизнес-результате.
/// </remarks>
public sealed class AnonymizationAuthorizationArchitectureTests
{

    /// <summary>
    /// Проверяет отсутствие реализаций по умолчанию в интерфейсах прикладного слоя.
    /// </summary>
    [Fact]
    public void ApplicationInterfaces_ContainOnlyDeclarations()
    {
        Type[] interfaces = typeof(ScanTextQuery).Assembly.GetTypes()
            .Where(type => type.IsInterface && type.Namespace?.StartsWith(
                "Anonymizer.Anonymization.Application",
                StringComparison.Ordinal) == true)
            .ToArray();

        Assert.NotEmpty(interfaces);

        foreach (Type contract in interfaces)
        {
            Assert.All(contract.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly),
                method => Assert.True(method.IsAbstract, $"{contract.Name}.{method.Name}"));
        }
    }

    /// <summary>
    /// Проверяет, что верхнеуровневые типы Domain и Application доступны в сборке модуля явно.
    /// </summary>
    [Fact]
    public void DomainAndApplicationTypes_ArePublic()
    {
        Type[] types = typeof(ScanTextQuery).Assembly.GetTypes()
            .Where(type => !type.IsNested && !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .Where(type => type.Namespace?.StartsWith("Anonymizer.Anonymization.Domain", StringComparison.Ordinal) == true ||
                type.Namespace?.StartsWith("Anonymizer.Anonymization.Application", StringComparison.Ordinal) == true)
            .ToArray();

        Assert.NotEmpty(types);
        Assert.All(types, type => Assert.True(type.IsPublic, type.FullName));
    }
    /// <summary>
    /// Проверяет, что ScanTextQuery объявляет согласованную политику только подтверждённой личности.
    /// </summary>
    [Fact]
    public void ScanTextQuery_ExplicitAuthorizationPolicy_IsResolved()
    {
        // Общий построитель читает собственные атрибуты типа запроса и без них обязан завершиться ошибкой.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ScanTextQuery>();

        // Согласованная политика требует вход, но не отдельное системное разрешение.
        Assert.False(policy.IsAnonymous);
        Assert.True(policy.RequiresAuthentication);
        Assert.Empty(policy.RequiredPermissions);
    }

    /// <summary>
    /// Проверяет, что каждый конкретный CQRS-тип production-сборки Anonymization имеет разбираемую политику доступа.
    /// </summary>
    [Fact]
    public void AllCqrsRequests_HaveExplicitAuthorizationPolicy()
    {
        // Собираем все конкретные классы запросов и команд, а не только известный ScanTextQuery.
        Type[] requests = FindCqrsRequestTypes();

        Assert.NotEmpty(requests);

        // Общий резолвер отклоняет отсутствие атрибута, конфликт и некорректное имя разрешения.
        foreach (Type requestType in requests)
        {
            AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve(requestType);

            Assert.NotNull(policy);
        }

        // Фиксируем единственный текущий сценарий и его политику.
        Assert.Contains(typeof(ScanTextQuery), requests);
        Assert.True(AuthorizationPolicyResolver.Resolve<ScanTextQuery>().RequiresAuthentication);
    }

    /// <summary>
    /// Проверяет, что запрос использует только общие атрибуты BuildingBlocks, а модуль не объявляет свои аналоги.
    /// </summary>
    [Fact]
    public void ScanTextQuery_UsesOnlyBuildingBlocksAuthorizationAttributes()
    {
        // Атрибут должен быть объявлен в общей сборке и непосредственно на типе запроса.
        HashSet<Type> sharedAttributes =
        [
            typeof(AllowAnonymousAttribute),
            typeof(RequireAuthenticationAttribute),
            typeof(RequirePermissionAttribute),
        ];
        Type[] applied = typeof(ScanTextQuery).GetCustomAttributesData()
            .Select(attribute => attribute.AttributeType)
            .Where(sharedAttributes.Contains)
            .ToArray();

        Assert.Equal(
            [typeof(RequireAuthenticationAttribute)],
            applied);

        // Локальная копия атрибута авторизации недопустима даже вне текущего запроса.
        Type[] localAnalogues = typeof(ScanTextQuery).Assembly.GetTypes()
            .Where(type => type.Namespace?.StartsWith(
                "Anonymizer.Anonymization",
                StringComparison.Ordinal) == true)
            .Where(type => type.Name is nameof(AllowAnonymousAttribute)
                or nameof(RequireAuthenticationAttribute)
                or nameof(RequirePermissionAttribute)
                || type.Name.EndsWith(
                    "AuthorizationAttribute",
                    StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(localAnalogues);
    }

    /// <summary>
    /// Проверяет, что бизнес-результат сценария не содержит технических ошибок конвейера.
    /// </summary>
    [Fact]
    public void BusinessResult_ContainsNoPipelineErrorVariants()
    {
        // Единственный маркер запроса должен указывать непосредственно на безопасный DTO.
        Type businessResult = FindBusinessResultType(typeof(ScanTextQuery));

        Assert.Equal(typeof(ScannedTextDto), businessResult);

        // Рекурсивная проверка отвергает технический вариант как на верхнем уровне, так и внутри вложенного union.
        Assert.False(ContainsPipelineError(businessResult));
        Assert.True(ContainsPipelineError(typeof(InvalidBusinessResult)));
    }

    /// <summary>
    /// Проверяет, что обработчик не зависит от FluentValidation или IValidator и возвращает только бизнес-DTO.
    /// </summary>
    [Fact]
    public void ScanTextQueryHandler_DoesNotDependOnValidatorOrFluentValidation()
    {
        // Проверяем все конструкторы, поля, свойства, методы и вложенные generic-аргументы, не фиксируя число зависимостей.
        Assert.Empty(FindFluentValidationDependencies(typeof(ScanTextQueryHandler)));

        // Обработчик реализует только общий бизнес-интерфейс с DTO и возвращает Task<ScannedTextDto>.
        Type handlerInterface = Assert.Single(typeof(ScanTextQueryHandler).GetInterfaces(), IsCqrsHandlerContract);

        Assert.Equal(typeof(ScannedTextDto), handlerInterface.GetGenericArguments()[1]);

        MethodInfo handle = typeof(ScanTextQueryHandler).GetMethod(nameof(ScanTextQueryHandler.HandleAsync))!;

        Assert.Equal(typeof(Task<ScannedTextDto>), handle.ReturnType);
    }

    /// <summary>
    /// Проверяет, что ScanTextQuery реализует CQRS-маркер с бизнес-DTO, а не с прежним union.
    /// </summary>
    [Fact]
    public void ScanTextQuery_DeclaresScannedTextDtoBusinessResult()
    {
        // У запроса должен остаться ровно один CQRS-маркер с ожидаемым типом результата.
        Type marker = Assert.Single(typeof(ScanTextQuery).GetInterfaces(), IsCqrsMarker);

        Assert.Equal(typeof(IQuery<ScannedTextDto>), marker);
    }

    /// <summary>
    /// Проверяет отсутствие локальных дубликатов ValidationFailed и FieldError в модуле.
    /// </summary>
    [Fact]
    public void AnonymizationAssembly_HasNoLocalValidationErrorDuplicates()
    {
        // Общие безопасные ошибки должны принадлежать BuildingBlocks, а не собираться заново в Anonymization.
        Assert.Equal(typeof(ValidationFailed).Assembly, typeof(PipelineError).Assembly);
        Assert.Equal(typeof(FieldError).Assembly, typeof(PipelineError).Assembly);
        Assert.DoesNotContain(
            typeof(ScanTextQuery).Assembly.GetTypes(),
            type => type.Namespace?.StartsWith(
                "Anonymizer.Anonymization",
                StringComparison.Ordinal) == true
                && type.Name is nameof(ValidationFailed) or nameof(FieldError));
    }

    /// <summary>
    /// Проверяет, что Anonymization не ссылается на сборки других бизнес-модулей или хоста.
    /// </summary>
    [Fact]
    public void AnonymizationAssembly_ReferencesOnlyAllowedContracts()
    {
        // Допустимы только BuildingBlocks и публичный контракт Identity; реализация Identity недоступна.
        string[] moduleReferences = typeof(ScanTextQuery).Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .OfType<string>()
            .Where(name => name.StartsWith(
                "Anonymizer.",
                StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ["Anonymizer.BuildingBlocks", "Anonymizer.Identity.Contracts"],
            moduleReferences);
    }


    /// <summary>
    /// Проверяет, что приложение и домен не используют внешний контракт личности.
    /// </summary>
    [Fact]
    public void ApplicationAndDomain_DoNotReferenceIdentityContractInSignatures()
    {
        Type[] types = typeof(ScanTextQuery).Assembly.GetTypes()
            .Where(type =>
                IsNamespaceOrDescendant(type.Namespace, "Anonymizer.Anonymization.Application") ||
                IsNamespaceOrDescendant(type.Namespace, "Anonymizer.Anonymization.Domain"))
            .ToArray();

        foreach (Type type in types)
        {
            foreach (Type reference in FindSignatureTypes(type).SelectMany(FlattenType))
            {
                Assert.NotEqual(
                    "Anonymizer.Identity.Contracts",
                    reference.Assembly.GetName().Name);
            }
        }
    }

    /// <summary>
    /// Проверяет, что объявления и сигнатуры типов домена не ссылаются на запрещённую инфраструктуру.
    /// </summary>
    /// <remarks>
    /// Анализируются базовые типы, интерфейсы, поля, свойства, индексаторы, события, конструкторы, методы,
    /// generic-ограничения, массивы, byref-типы и вложенные аргументы обобщений. Произвольные вызовы внутри тел
    /// методов метаданные сигнатур не раскрывают; их анализ потребовал бы отдельного IL-анализатора.
    /// </remarks>
    [Fact]
    public void DomainTypeSignatures_DoNotReferenceForbiddenDependencies()
    {
        // Отбираем собственный домен по точному пространству имён и его дочерним пространствам.
        Assembly assembly = typeof(ScanTextQuery).Assembly;
        Type[] domainTypes = assembly.GetTypes()
            .Where(type => IsNamespaceOrDescendant(
                type.Namespace,
                "Anonymizer.Anonymization.Domain"))
            .Where(type => !type.IsDefined(
                typeof(CompilerGeneratedAttribute),
                inherit: false))
            .ToArray();

        Assert.NotEmpty(domainTypes);

        // Каждый тип из сигнатуры, включая generic-ограничения и аргументы, должен принадлежать разрешённой области.
        foreach (Type domainType in domainTypes)
        {
            foreach (Type referencedType in FindSignatureTypes(domainType).SelectMany(FlattenType))
            {
                Assert.True(
                    IsAllowedDomainDependency(referencedType),
                    $"{domainType.FullName} в сигнатуре ссылается на запрещённый тип {referencedType.FullName}.");
            }
        }
    }

    /// <summary>
    /// Проверяет, что инфраструктурный HTTP-клиент не считается допустимой зависимостью домена.
    /// </summary>
    [Fact]
    public void IsAllowedDomainDependency_HttpClient_ReturnsFalse()
    {
        // Проверяется только тип метаданных; экземпляр HttpClient не создаётся.
        Assert.False(IsAllowedDomainDependency(typeof(HttpClient)));
    }

    /// <summary>
    /// Проверяет, что файловый поток не считается допустимой зависимостью домена.
    /// </summary>
    [Fact]
    public void IsAllowedDomainDependency_FileStream_ReturnsFalse()
    {
        // Пространство System.IO запрещено целиком, поскольку домен не выполняет файловый ввод-вывод.
        Assert.False(IsAllowedDomainDependency(typeof(FileStream)));
    }

    /// <summary>
    /// Проверяет, что сетевой сокет не считается допустимой зависимостью домена.
    /// </summary>
    [Fact]
    public void IsAllowedDomainDependency_Socket_ReturnsFalse()
    {
        // Пространство System.Net.Sockets входит в запрещённое System.Net.
        Assert.False(IsAllowedDomainDependency(typeof(Socket)));
    }

    /// <summary>
    /// Проверяет, что подключение к базе данных не считается допустимой зависимостью домена.
    /// </summary>
    [Fact]
    public void IsAllowedDomainDependency_DbConnection_ReturnsFalse()
    {
        // Абстрактный тип пространства System.Data.Common проверяется без открытия соединения.
        Assert.False(IsAllowedDomainDependency(typeof(DbConnection)));
    }

    /// <summary>
    /// Проверяет, что контракт FluentValidation не считается допустимой зависимостью домена.
    /// </summary>
    [Fact]
    public void IsAllowedDomainDependency_Validator_ReturnsFalse()
    {
        // Даже вложенный обобщённый интерфейс валидатора должен классифицироваться как запрещённый.
        Assert.False(IsAllowedDomainDependency(typeof(IValidator<ScanTextQuery>)));
    }

    /// <summary>
    /// Проверяет, что разрешённые стандартные, доменные типы и общие результаты проходят классификатор.
    /// </summary>
    [Fact]
    public void IsAllowedDomainDependency_StandardAndDomainTypes_ReturnsTrue()
    {
        // Положительный контроль покрывает примитивы, память, строки, коллекции, домен и BuildingBlocks.Results.
        Type[] allowedTypes =
        [
            typeof(string),
            typeof(long),
            typeof(CancellationToken),
            typeof(ReadOnlySpan<char>),
            typeof(IReadOnlyList<Finding>),
            typeof(TextRange),
            typeof(SourceText),
            typeof(Finding),
            typeof(EntityCategory),
            typeof(OperationError),
            typeof(Result<TextRange, OperationError>),
        ];

        foreach (Type type in allowedTypes)
        {
            Assert.True(
                IsAllowedDomainDependency(type),
                $"Тип {type.FullName} должен быть разрешён домену.");
        }
    }

    /// <summary>
    /// Проверяет обнаружение запрещённого интерфейса FluentValidation среди реализованных интерфейсов типа.
    /// </summary>
    [Fact]
    public void FindSignatureTypes_ForbiddenInterface_IsDetected()
    {
        // Проверяем интерфейс, унаследованный от запрещённого контракта, без реализации и создания экземпляра.
        Assert.Contains(
            typeof(IValidator<ScanTextQuery>),
            FindFluentValidationDependencies(typeof(IForbiddenValidatorContract)));
    }

    /// <summary>
    /// Проверяет обнаружение запрещённого базового класса HttpClient.
    /// </summary>
    [Fact]
    public void FindSignatureTypes_ForbiddenBaseType_IsDetected()
    {
        // Наследование от HttpClient фиксируется в метаданных, но экземпляр не создаётся и сеть не используется.
        Type[] dependencies = FindSignatureTypes(typeof(ForbiddenHttpClientBaseHost)).SelectMany(FlattenType).ToArray();

        Assert.Contains(typeof(HttpClient), dependencies);
    }

    /// <summary>
    /// Проверяет обнаружение валидатора внутри нескольких уровней вложенных generic-аргументов.
    /// </summary>
    [Fact]
    public void FindSignatureTypes_NestedGenericDependency_IsDetected()
    {
        // Тип свойства содержит IValidator<ScanTextQuery> внутри словаря, списка и массива.
        Assert.Contains(
            typeof(IValidator<ScanTextQuery>),
            FindFluentValidationDependencies(typeof(NestedValidatorCollectionHost)));
    }

    /// <summary>
    /// Проверяет обнаружение запрещённого элемента массива в сигнатуре свойства.
    /// </summary>
    [Fact]
    public void FindSignatureTypes_ForbiddenArrayElement_IsDetected()
    {
        // Массив валидаторов раскрывается до типа элемента.
        Assert.Contains(
            typeof(IValidator<ScanTextQuery>),
            FindFluentValidationDependencies(typeof(ValidatorArrayHost)));
    }

    /// <summary>
    /// Проверяет обнаружение запрещённого ограничения generic-параметра типа.
    /// </summary>
    [Fact]
    public void FindSignatureTypes_ForbiddenGenericConstraint_IsDetected()
    {
        // Ограничение where T : IValidator<ScanTextQuery> должно попасть в граф сигнатур.
        Assert.Contains(
            typeof(IValidator<ScanTextQuery>),
            FindFluentValidationDependencies(typeof(ForbiddenConstraintHost<>)));
    }

    /// <summary>
    /// Проверяет, что запрещённый валидатор обнаруживается в параметре конструктора.
    /// </summary>
    [Fact]
    public void FindValidatorDependencies_ValidatorInConstructor_IsDetected()
    {
        // Единственный тип зависимости контрольного класса приходит через параметр конструктора.
        Assert.Contains(
            typeof(IValidator<ScanTextQuery>),
            FindFluentValidationDependencies(typeof(ValidatorConstructorHost)));
    }

    /// <summary>
    /// Проверяет, что запрещённый валидатор обнаруживается в типе поля.
    /// </summary>
    [Fact]
    public void FindValidatorDependencies_ValidatorInField_IsDetected()
    {
        // Поле имеет тип IValidator<ScanTextQuery>, а метод чтения возвращает уже безопасный object.
        Assert.Contains(
            typeof(IValidator<ScanTextQuery>),
            FindFluentValidationDependencies(typeof(ValidatorFieldHost)));
    }

    /// <summary>
    /// Проверяет, что запрещённый валидатор обнаруживается в типе свойства.
    /// </summary>
    [Fact]
    public void FindValidatorDependencies_ValidatorInProperty_IsDetected()
    {
        // Автосвойство раскрывает тип IValidator<ScanTextQuery> без вызова геттера или сеттера.
        Assert.Contains(
            typeof(IValidator<ScanTextQuery>),
            FindFluentValidationDependencies(typeof(ValidatorPropertyHost)));
    }

    /// <summary>
    /// Проверяет, что запрещённый валидатор обнаруживается во вложенной коллекции.
    /// </summary>
    [Fact]
    public void FindValidatorDependencies_ValidatorInNestedCollection_IsDetected()
    {
        // Вложенные IReadOnlyDictionary, List и массив должны раскрываться до аргумента IValidator<ScanTextQuery>.
        Assert.Contains(
            typeof(IValidator<ScanTextQuery>),
            FindFluentValidationDependencies(typeof(ValidatorNestedCollectionHost)));
    }

    /// <summary>
    /// Проверяет, что класс с несколькими допустимыми прикладными зависимостями не считается нарушителем.
    /// </summary>
    [Fact]
    public void FindValidatorDependencies_MultipleAllowedDependencies_ReturnsEmpty()
    {
        // Проверка отсутствия FluentValidation не должна ограничивать число обоснованных прикладных зависимостей.
        Assert.Empty(FindFluentValidationDependencies(typeof(MultipleAllowedDependenciesHost)));
    }

    /// <summary>
    /// Заведомо недопустимый бизнес-результат для отрицательного контроля рекурсивной проверки.
    /// </summary>
    private readonly union InvalidBusinessResult(
        string,
        ValidationFailed);

    /// <summary>
    /// Находит все конкретные классы production-сборки Anonymization с маркером команды или запроса.
    /// </summary>
    /// <returns>Упорядоченный массив типов запросов и команд.</returns>
    private static Type[] FindCqrsRequestTypes()
    {
        // Отбрасываем абстракции, интерфейсы и открытые generic-типы, оставляя реальные CQRS-сообщения.
        return typeof(ScanTextQuery).Assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters)
            .Where(type => type.GetInterfaces().Any(IsCqrsMarker))
            .OrderBy(
                type => type.FullName,
                StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Проверяет, является ли интерфейс закрытым маркером CQRS-команды или запроса.
    /// </summary>
    /// <param name="contract">Проверяемый интерфейс.</param>
    /// <returns><see langword="true"/> для закрытого <see cref="ICommand{TResult}"/> или <see cref="IQuery{TResult}"/>.</returns>
    private static bool IsCqrsMarker(Type contract)
    {
        // Маркер обязан быть закрытым generic-интерфейсом.
        if (!contract.IsGenericType)
        {
            return false;
        }

        // Сравниваем определение с двумя допустимыми маркерами CQRS.
        Type definition = contract.GetGenericTypeDefinition();

        return definition == typeof(ICommand<>) || definition == typeof(IQuery<>);
    }

    /// <summary>
    /// Проверяет, является ли интерфейс закрытым контрактом обработчика команды или запроса.
    /// </summary>
    /// <param name="contract">Проверяемый интерфейс.</param>
    /// <returns><see langword="true"/> для обработчика CQRS.</returns>
    private static bool IsCqrsHandlerContract(Type contract)
    {
        // Обработчик отличаем по определению generic-интерфейса.
        return contract.IsGenericType
            && contract.GetGenericTypeDefinition() is var definition
            && (definition == typeof(ICommandHandler<,>) || definition == typeof(IQueryHandler<,>));
    }

    /// <summary>
    /// Возвращает тип бизнес-результата из маркера запроса или команды.
    /// </summary>
    /// <param name="requestType">Конкретный тип CQRS-сообщения.</param>
    /// <returns>Тип <c>TResult</c> реализованного маркера.</returns>
    private static Type FindBusinessResultType(Type requestType)
    {
        // Маркер должен быть ровно один: один сценарий имеет один бизнес-результат.
        Type marker = Assert.Single(requestType.GetInterfaces(), IsCqrsMarker);

        return marker.GetGenericArguments()[0];
    }

    /// <summary>
    /// Проверяет наличие технического типа ошибки конвейера внутри union и его вложенных вариантов.
    /// </summary>
    /// <param name="type">Проверяемый тип результата.</param>
    /// <returns>Признак присутствия технического варианта.</returns>
    private static bool ContainsPipelineError(Type type)
    {
        // Обходим только нативные union-типы, не считая обычные DTO и их свойства техническими ошибками.
        var pending = new Stack<Type>();
        var visited = new HashSet<Type>();
        pending.Push(type);

        while (pending.TryPop(out Type? current))
        {
            // Любой технический тип конвейера запрещён в бизнес-результате.
            if (current == typeof(ValidationFailed) || current == typeof(PipelineError)
                || current == typeof(Unauthenticated) || current == typeof(Forbidden))
            {
                return true;
            }

            // Обычные классы и структуры не являются union и дальше не разворачиваются.
            if (!visited.Add(current) || !current.IsDefined(
                typeof(UnionAttribute),
                inherit: false))
            {
                continue;
            }

            // Каждый вариант нативного union представлен конструктором с единственным параметром.
            foreach (ConstructorInfo constructor in current.GetConstructors())
            {
                if (constructor.GetParameters() is [ParameterInfo variant])
                {
                    pending.Push(variant.ParameterType);
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Разворачивает элементные типы, аргументы обобщений и ограничения generic-параметров без повторного обхода.
    /// </summary>
    /// <param name="type">Исходный тип сигнатуры.</param>
    /// <returns>Последовательность типов графа метаданных, включая вложенные зависимости.</returns>
    private static IEnumerable<Type> FlattenType(Type type)
    {
        // Множество посещённых типов локально для вызова и защищает от самоссылочных generic-ограничений.
        var visited = new HashSet<Type>();
        return FlattenTypeCore(
            type,
            visited);
    }

    /// <summary>
    /// Рекурсивно обходит тип, его элемент, аргументы и ограничения с защитой от циклов.
    /// </summary>
    /// <param name="type">Очередной тип графа.</param>
    /// <param name="visited">Уже посещённые типы текущего обхода.</param>
    /// <returns>Типы графа в порядке обхода в глубину.</returns>
    private static IEnumerable<Type> FlattenTypeCore(
        Type type,
        HashSet<Type> visited)
    {
        // Повторно встреченный тип уже раскрыт в этом обходе, включая возможные циклы ограничений.
        if (!visited.Add(type))
        {
            yield break;
        }

        yield return type;

        // Массив, указатель и byref ссылаются на тип элемента, который проверяется отдельно.
        if (type.HasElementType)
        {
            foreach (Type nested in FlattenTypeCore(
                type.GetElementType()!,
                visited))
            {
                yield return nested;
            }
        }

        // У generic-параметра раскрываются все ограничения, включая вложенные generic-аргументы.
        if (type.IsGenericParameter)
        {
            foreach (Type constraint in type.GetGenericParameterConstraints())
            {
                foreach (Type nested in FlattenTypeCore(
                    constraint,
                    visited))
                {
                    yield return nested;
                }
            }

            yield break;
        }

        // Аргументы constructed-типа могут содержать запрещённые зависимости на любой глубине.
        if (type.IsGenericType)
        {
            foreach (Type argument in type.GetGenericArguments())
            {
                foreach (Type nested in FlattenTypeCore(
                    argument,
                    visited))
                {
                    yield return nested;
                }
            }
        }
    }

    /// <summary>
    /// Возвращает типы из объявлений и сигнатур типа без анализа инструкций внутри тел методов.
    /// </summary>
    /// <param name="type">Проверяемый тип метаданных.</param>
    /// <returns>Базовые типы, интерфейсы, поля, свойства, индексаторы, события, конструкторы, методы и ограничения.</returns>
    private static IEnumerable<Type> FindSignatureTypes(Type type)
    {
        // Наследование и реализованные интерфейсы являются частью декларации типа.
        for (Type? baseType = type.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            yield return baseType;
        }

        foreach (Type contract in type.GetInterfaces())
        {
            yield return contract;
        }

        // Ограничения generic-параметров самого типа проверяются до членов.
        foreach (Type argument in type.GetGenericArguments())
        {
            foreach (Type constraint in argument.GetGenericParameterConstraints())
            {
                yield return constraint;
            }
        }

        // Поля, свойства и индексаторы покрывают состояние и публичные контракты.
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (FieldInfo field in type.GetFields(all))
        {
            yield return field.FieldType;
        }

        foreach (PropertyInfo property in type.GetProperties(all))
        {
            yield return property.PropertyType;

            foreach (ParameterInfo indexParameter in property.GetIndexParameters())
            {
                yield return indexParameter.ParameterType;
            }
        }

        foreach (EventInfo @event in type.GetEvents(all))
        {
            yield return @event.EventHandlerType!;
        }

        // Сигнатуры методов и всех конструкторов раскрывают параметры, возврат и ограничения методов.
        foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
        {
            foreach (Type genericArgument in method.GetGenericArguments())
            {
                foreach (Type constraint in genericArgument.GetGenericParameterConstraints())
                {
                    yield return constraint;
                }
            }

            foreach (ParameterInfo parameter in method.GetParameters())
            {
                yield return parameter.ParameterType;
            }

            if (method is MethodInfo methodInfo)
            {
                yield return methodInfo.ReturnType;
            }
        }
    }

    /// <summary>
    /// Находит зависимости FluentValidation в объявлениях и сигнатурах типа.
    /// </summary>
    /// <param name="type">Проверяемый тип метаданных.</param>
    /// <returns>Уникальные типы из пространства FluentValidation и его дочерних пространств.</returns>
    private static Type[] FindFluentValidationDependencies(Type type)
    {
        // Пространство FluentValidation и его потомки запрещены независимо от глубины вложения generic-типов.
        return FindSignatureTypes(type)
            .SelectMany(FlattenType)
            .Where(dependency => IsNamespaceOrDescendant(
                dependency.Namespace,
                "FluentValidation"))
            .Distinct()
            .ToArray();
    }

    /// <summary>
    /// Проверяет, что пространство имён равно корневому или является его дочерним с разделителем-точкой.
    /// </summary>
    /// <param name="ns">Проверяемое пространство имён.</param>
    /// <param name="root">Разрешённое или запрещённое корневое пространство имён.</param>
    /// <returns><see langword="true"/> только для точного совпадения или начала <c>root.</c>.</returns>
    private static bool IsNamespaceOrDescendant(
        string? ns,
        string root)
    {
        // Проверка с точкой не позволяет принять DomainSomethingElse за дочернее пространство Domain.
        return ns is not null
            && (ns.Equals(
                root,
                StringComparison.Ordinal)
                || ns.StartsWith(
                    root + ".",
                    StringComparison.Ordinal));
    }

    /// <summary>
    /// Проверяет допустимость типа сигнатуры домена по явным правилам пространства имён.
    /// </summary>
    /// <param name="type">Тип из сигнатуры или generic-ограничения.</param>
    /// <returns><see langword="true"/> для разрешённых стандартных, доменных типов и общих результатов.</returns>
    private static bool IsAllowedDomainDependency(Type type)
    {
        // Элемент массива, указатель или byref классифицируются по фактическому целевому типу.
        if (type.HasElementType)
        {
            return IsAllowedDomainDependency(type.GetElementType()!);
        }

        // Обобщённый параметр раскрывается отдельно через свои ограничения в графе FlattenType.
        if (type.IsGenericParameter)
        {
            return true;
        }

        string? ns = type.Namespace;

        if (IsForbiddenDomainNamespace(ns))
        {
            return false;
        }

        // Из System безусловно запрещены только инфраструктурные пространства; обычные типы и коллекции допустимы.
        return IsNamespaceOrDescendant(
            ns,
            "System")
            || IsNamespaceOrDescendant(
                ns,
                "Anonymizer.Anonymization.Domain")
            || IsNamespaceOrDescendant(
                ns,
                "Anonymizer.BuildingBlocks.Results");
    }

    /// <summary>
    /// Проверяет, находится ли пространство имён в явном списке запрещённой инфраструктуры.
    /// </summary>
    /// <param name="ns">Проверяемое пространство имён.</param>
    /// <returns><see langword="true"/> для запрещённого корня или любого его дочернего пространства.</returns>
    private static bool IsForbiddenDomainNamespace(string? ns)
    {
        // Список охватывает сеть, файловый ввод-вывод, БД, веб-хостинг, DI, логирование, ORM и чужие слои модуля.
        string[] forbiddenRoots =
        [
            "System.Net",
            "System.IO",
            "System.Data",
            "Microsoft.AspNetCore",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.Extensions.DependencyInjection",
            "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.Logging",
            "Npgsql",
            "FluentValidation",
            "Anonymizer.Anonymization.Application",
            "Anonymizer.Anonymization.Infrastructure",
            "Anonymizer.Anonymization.Presentation",
        ];

        return forbiddenRoots.Any(root => IsNamespaceOrDescendant(
            ns,
            root));
    }

    /// <summary>
    /// Контрольный запрещённый интерфейс, наследующий IValidator для проверки обнаружения интерфейсов.
    /// </summary>
    private interface IForbiddenValidatorContract : IValidator<ScanTextQuery>;

    /// <summary>
    /// Контрольный тип с запрещённым базовым классом HttpClient.
    /// </summary>
    private sealed class ForbiddenHttpClientBaseHost : HttpClient
    {
    }

    /// <summary>
    /// Контрольный тип со свойством, содержащим вложенную коллекцию валидаторов.
    /// </summary>
    private sealed class NestedValidatorCollectionHost
    {
        /// <summary>
        /// Возвращает или задаёт вложенную коллекцию валидаторов для проверки метаданных.
        /// </summary>
        public IReadOnlyDictionary<string, List<IValidator<ScanTextQuery>[]>>? Validators { get; set; }
    }

    /// <summary>
    /// Контрольный тип со свойством-массивом валидаторов.
    /// </summary>
    private sealed class ValidatorArrayHost
    {
        /// <summary>
        /// Возвращает или задаёт массив валидаторов для проверки метаданных элемента массива.
        /// </summary>
        public IValidator<ScanTextQuery>[]? Validators { get; set; }
    }

    /// <summary>
    /// Контрольный обобщённый тип с запрещённым ограничением параметра.
    /// </summary>
    /// <typeparam name="T">Параметр, ограниченный интерфейсом валидатора.</typeparam>
    private sealed class ForbiddenConstraintHost<T>
        where T : IValidator<ScanTextQuery>
    {
    }

    /// <summary>
    /// Контрольный тип, получающий валидатор только через параметр конструктора.
    /// </summary>
    private sealed class ValidatorConstructorHost
    {
        /// <summary>
        /// Создаёт контрольный тип и проверяет переданный параметр без сохранения зависимости.
        /// </summary>
        /// <param name="validator">Запрещённая зависимость, обнаруживаемая в метаданных конструктора.</param>
        public ValidatorConstructorHost(IValidator<ScanTextQuery> validator)
        {
            // Проверяем аргумент, чтобы параметр не был неиспользуемым.
            ArgumentNullException.ThrowIfNull(validator);
        }
    }

    /// <summary>
    /// Контрольный тип, содержащий валидатор только в типе закрытого поля.
    /// </summary>
    private sealed class ValidatorFieldHost
    {
        private readonly IValidator<ScanTextQuery>? _validator;

        /// <summary>
        /// Инициализирует поле безопасным отсутствием значения, не раскрывая FluentValidation в параметрах конструктора.
        /// </summary>
        public ValidatorFieldHost()
        {
            // Поле остаётся пустым во время выполнения; его тип проверяется только через метаданные.
            _validator = null;
        }

        /// <summary>
        /// Возвращает значение поля как безопасный object, не раскрывая FluentValidation в сигнатуре метода.
        /// </summary>
        /// <returns>Значение поля или <see langword="null"/>.</returns>
        public object? ReadValidator()
        {
            // Чтение не позволяет удалить поле как неиспользуемое и не раскрывает запрещённый тип в возврате.
            return _validator;
        }
    }

    /// <summary>
    /// Контрольный тип, содержащий валидатор только в типе автоматического свойства.
    /// </summary>
    private sealed class ValidatorPropertyHost
    {
        /// <summary>
        /// Возвращает или задаёт валидатор для проверки метаданных свойства.
        /// </summary>
        public IValidator<ScanTextQuery>? Validator { get; set; }
    }

    /// <summary>
    /// Контрольный тип с валидатором внутри многоуровневой generic-коллекции.
    /// </summary>
    private sealed class ValidatorNestedCollectionHost
    {
        /// <summary>
        /// Возвращает или задаёт вложенную коллекцию валидаторов для проверки рекурсивного обхода.
        /// </summary>
        public IReadOnlyDictionary<string, List<IValidator<ScanTextQuery>[]>>? Validators { get; set; }
    }

    /// <summary>
    /// Безопасная прикладная зависимость, используемая в положительном контроле отсутствия FluentValidation.
    /// </summary>
    private interface ISafeDependency;

    /// <summary>
    /// Контрольный тип с несколькими допустимыми зависимостями и без FluentValidation.
    /// </summary>
    private sealed class MultipleAllowedDependenciesHost
    {
        /// <summary>
        /// Создаёт контрольный класс с несколькими прикладными зависимостями.
        /// </summary>
        /// <param name="text">Строковый параметр.</param>
        /// <param name="detector">Допустимый порт детектора.</param>
        /// <param name="dependencies">Допустимая коллекция прикладных зависимостей.</param>
        /// <param name="cancellationToken">Допустимый токен отмены в конце списка параметров.</param>
        public MultipleAllowedDependenciesHost(
            string text,
            IEntityDetector detector,
            IReadOnlyList<ISafeDependency>? dependencies,
            CancellationToken cancellationToken)
        {
            // Используем параметры без создания объектов, чтобы контрольный тип существовал только в метаданных.
            _ = text;
            _ = detector;
            _ = cancellationToken;
            _ = dependencies;
        }
    }
}
