/**
 * HTTP-контракты Identity. Сессия и защитная cookie управляются браузером:
 * ни токены, ни пароли не сохраняются клиентом.
 */
export type UserRole = "Admin" | "User"

export type UserProfile = {
    id: string
    email: string
    role: UserRole
}

export type UserAccountInput = {
    email: string
    username: string
    password: string
    firstName: string
    lastName: string
    patronymic?: string | null
}

export type Session = {
    sessionId: string
    isCurrent: boolean
    createdAtUtc: string
    expiresAtUtc: string
    lastActivityAtUtc: string | null
    ipAddress: string | null
    userAgent: string | null
}

type FieldErrors = Readonly<Record<string, readonly string[]>>

export class ApiProblem extends Error {
    readonly status: number
    readonly code: string | undefined
    readonly errors: FieldErrors

    constructor(
        status: number,
        message: string,
        code?: string,
        errors: FieldErrors = {},
    ) {
        super(message)

        this.name = "ApiProblem"
        this.status = status
        this.code = code
        this.errors = errors
    }
}

type JsonObject = Record<string, unknown>
type HttpMethod = "GET" | "POST" | "DELETE" | "PUT"

const authPath = "/api/auth"
const csrfPath = authPath + "/csrf"
const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

function object(value: unknown): JsonObject | null {
    if (typeof value !== "object" || value === null || Array.isArray(value)) {
        return null
    }

    return value as JsonObject
}

function malformedResponse(status: number): ApiProblem {
    return new ApiProblem(
        status,
        "Сервер вернул неожиданный ответ.",
        "client.invalid_response",
    )
}

function pathId(id: string): string {
    if (!guidPattern.test(id)) {
        throw new ApiProblem(
            0,
            "Некорректный идентификатор.",
            "client.invalid_identifier",
        )
    }

    return id
}

function requireHttps(): void {
    if (globalThis.location?.protocol !== "https:") {
        throw new ApiProblem(
            0,
            "Для этого действия требуется защищённое подключение HTTPS.",
            "client.https_required",
        )
    }
}

function fallbackMessage(status: number): string {
    switch (status) {
        case 400:
            return "Проверьте введённые данные."
        case 401:
            return "Требуется вход в систему."
        case 403:
            return "Доступ запрещён."
        case 404:
            return "Запрошенное действие или ресурс недоступны."
        case 409:
            return "Не удалось выполнить действие. Проверьте состояние и повторите попытку."
        case 429:
            return "Слишком много запросов. Повторите попытку позже."
        default:
            return "Не удалось выполнить запрос. Повторите попытку позже."
    }
}

function safeFieldErrors(value: unknown): FieldErrors {
    const source = object(value)
    const result: Record<string, readonly string[]> = Object.create(null)

    if (!source) {
        return result
    }

    for (const [field, messages] of Object.entries(source).slice(0, 40)) {
        if (!/^[a-z][a-z0-9_.\[\]-]{0,100}$/i.test(field) ||
            ["__proto__", "constructor", "prototype"].includes(field) ||
            !Array.isArray(messages)) {
            continue
        }

        const safe = messages
            .filter((message): message is string => typeof message === "string")
            .map(message => message.slice(0, 500))
            .filter(message => message.trim().length > 0)
            .slice(0, 10)

        if (safe.length > 0) {
            result[field] = safe
        }
    }

    return result
}

async function problem(response: Response): Promise<ApiProblem> {
    const status = response.status

    // Внутренние ошибки и HTML-ответы не содержат публичного контракта ProblemDetails.
    if (status >= 500) {
        return new ApiProblem(status, fallbackMessage(status))
    }

    const contentType = response.headers.get("Content-Type") ?? ""
    if (!contentType.toLowerCase().includes("json")) {
        return new ApiProblem(status, fallbackMessage(status))
    }

    let details: JsonObject | null
    try {
        details = object(await response.json())
    } catch {
        return new ApiProblem(status, fallbackMessage(status))
    }

    if (!details) {
        return new ApiProblem(status, fallbackMessage(status))
    }

    const code = typeof details.code === "string" &&
        /^[a-z0-9_.-]{1,100}$/i.test(details.code)
        ? details.code
        : undefined
    const title = typeof details.title === "string" && details.title.trim()
        ? details.title.slice(0, 500)
        : fallbackMessage(status)

    // Не выводим detail, exception, instance или необработанное тело ответа.
    return new ApiProblem(status, title, code, safeFieldErrors(details.errors))
}

async function send(
    path: string,
    method: HttpMethod,
    body?: JsonObject | FormData | Blob,
    token?: string,
    signal?: AbortSignal,
    extraHeaders?: Readonly<Record<string, string>>,
): Promise<Response> {
    requireHttps()

    const headers = new Headers({ Accept: "application/json, application/problem+json" })
    if (body instanceof Blob) {
        headers.set("Content-Type", "application/octet-stream")
    } else if (body !== undefined && !(body instanceof FormData)) {
        headers.set("Content-Type", "application/json")
    }

    for (const [name, value] of Object.entries(extraHeaders ?? {})) {
        headers.set(name, value)
    }

    if (token !== undefined) {
        headers.set("X-CSRF-TOKEN", token)
    }

    let response: Response
    try {
        response = await fetch(path, {
            method,
            headers,
            body: body === undefined || body instanceof FormData || body instanceof Blob ? body : JSON.stringify(body),
            credentials: "same-origin",
            mode: "same-origin",
            cache: "no-store",
            redirect: "error",
            signal,
        })
    } catch {
        // Не повторяем запрос: при обрыве связи операция уже могла быть выполнена.
        throw new ApiProblem(
            0,
            "Не удалось связаться с сервером. Проверьте подключение.",
            "client.network_error",
        )
    }

    if (!response.ok) {
        throw await problem(response)
    }

    return response
}

async function responseJson(response: Response): Promise<unknown> {
    const contentType = response.headers.get("Content-Type") ?? ""
    if (!contentType.toLowerCase().includes("json")) {
        throw malformedResponse(response.status)
    }

    try {
        return await response.json()
    } catch {
        throw malformedResponse(response.status)
    }
}

async function csrfToken(signal?: AbortSignal): Promise<string> {
    const response = await send(csrfPath, "GET", undefined, undefined, signal)
    const data = object(await responseJson(response))
    const token = data?.token

    if (typeof token !== "string" || token.trim().length === 0 || /[\r\n]/.test(token)) {
        throw malformedResponse(response.status)
    }

    return token
}

async function mutate(
    path: string,
    method: "POST" | "DELETE" | "PUT",
    body?: JsonObject | FormData | Blob,
    signal?: AbortSignal,
    extraHeaders?: Readonly<Record<string, string>>,
): Promise<Response> {
    // Токен привязан к текущей личности. Запрашиваем свежий перед каждым изменением.
    const token = await csrfToken(signal)

    return await send(path, method, body, token, signal, extraHeaders)
}

function accountBody(input: UserAccountInput): JsonObject {
    return {
        email: input.email,
        username: input.username,
        password: input.password,
        firstName: input.firstName,
        lastName: input.lastName,
        patronymic: input.patronymic ?? null,
    }
}

async function userProfile(response: Response): Promise<UserProfile> {
    const data = object(await responseJson(response))

    if (!data ||
        typeof data.id !== "string" || !guidPattern.test(data.id) ||
        typeof data.email !== "string" ||
        (data.role !== "Admin" && data.role !== "User")) {
        throw malformedResponse(response.status)
    }

    return {
        id: data.id,
        email: data.email,
        role: data.role,
    }
}

function nullableString(value: unknown): value is string | null {
    return value === null || typeof value === "string"
}

function sessionData(value: unknown, status: number): Session {
    const data = object(value)

    if (!data ||
        typeof data.sessionId !== "string" || !guidPattern.test(data.sessionId) ||
        typeof data.isCurrent !== "boolean" ||
        typeof data.createdAtUtc !== "string" ||
        typeof data.expiresAtUtc !== "string" ||
        !nullableString(data.lastActivityAtUtc) ||
        !nullableString(data.ipAddress) ||
        !nullableString(data.userAgent)) {
        throw malformedResponse(status)
    }

    return {
        sessionId: data.sessionId,
        isCurrent: data.isCurrent,
        createdAtUtc: data.createdAtUtc,
        expiresAtUtc: data.expiresAtUtc,
        lastActivityAtUtc: data.lastActivityAtUtc,
        ipAddress: data.ipAddress,
        userAgent: data.userAgent,
    }
}

async function sessionsResponse(response: Response): Promise<Session[]> {
    const data = await responseJson(response)

    if (!Array.isArray(data)) {
        throw malformedResponse(response.status)
    }

    return data.map(value => sessionData(value, response.status))
}

function expectStatus(response: Response, expected: number): void {
    if (response.status !== expected) {
        throw malformedResponse(response.status)
    }
}

export const identityApi = {
    async login(email: string, password: string): Promise<UserProfile> {
        const response = await mutate(authPath + "/login", "POST", { email, password })

        expectStatus(response, 200)
        return await userProfile(response)
    },

    async register(input: UserAccountInput): Promise<UserProfile> {
        const response = await mutate(authPath + "/register", "POST", accountBody(input))

        expectStatus(response, 201)
        return await userProfile(response)
    },

    async setup(input: UserAccountInput, setupSecret: string): Promise<UserProfile> {
        const response = await mutate(
            authPath + "/setup",
            "POST",
            { ...accountBody(input), setupSecret },
        )

        expectStatus(response, 201)
        return await userProfile(response)
    },

    async me(): Promise<UserProfile> {
        const response = await send(authPath + "/me", "GET")

        expectStatus(response, 200)
        return await userProfile(response)
    },

    async changePassword(currentPassword: string, newPassword: string): Promise<void> {
        const response = await mutate(
            authPath + "/change-password",
            "POST",
            { currentPassword, newPassword },
        )

        expectStatus(response, 204)
    },

    async logout(): Promise<void> {
        const response = await mutate(authPath + "/logout", "POST")

        expectStatus(response, 204)
    },

    async sessions(): Promise<Session[]> {
        const response = await send(authPath + "/sessions", "GET")

        expectStatus(response, 200)
        return await sessionsResponse(response)
    },

    async revokeSession(sessionId: string): Promise<void> {
        const response = await mutate(authPath + "/sessions/" + pathId(sessionId), "DELETE")

        expectStatus(response, 204)
    },

    async logoutOtherSessions(): Promise<void> {
        const response = await mutate(authPath + "/logout-other-sessions", "POST")

        expectStatus(response, 204)
    },

    async logoutAll(): Promise<void> {
        const response = await mutate(authPath + "/logout-all", "POST")

        expectStatus(response, 204)
    },

    async createUser(input: UserAccountInput, role: UserRole): Promise<UserProfile> {
        const response = await mutate(
            authPath + "/users",
            "POST",
            { ...accountBody(input), role },
        )

        expectStatus(response, 201)
        return await userProfile(response)
    },

    async userSessions(userId: string): Promise<Session[]> {
        const response = await send(authPath + "/users/" + pathId(userId) + "/sessions", "GET")

        expectStatus(response, 200)
        return await sessionsResponse(response)
    },

    async revokeUserSession(userId: string, sessionId: string): Promise<void> {
        const response = await mutate(
            authPath + "/users/" + pathId(userId) + "/sessions/" + pathId(sessionId),
            "DELETE",
        )

        expectStatus(response, 204)
    },

    async revokeUserSessions(userId: string): Promise<void> {
        const response = await mutate(authPath + "/users/" + pathId(userId) + "/sessions", "DELETE")

        expectStatus(response, 204)
    },

    async requestEmailConfirmation(email: string): Promise<void> {
        const response = await mutate("/account/confirm-email/request", "POST", { email })

        expectStatus(response, 202)
    },

    async confirmEmail(token: string): Promise<void> {
        const response = await mutate("/account/confirm-email", "POST", { token })

        expectStatus(response, 204)
    },

    async requestPasswordReset(email: string): Promise<void> {
        const response = await mutate("/account/reset-password/request", "POST", { email })

        expectStatus(response, 202)
    },

    async resetPassword(token: string, newPassword: string): Promise<void> {
        const response = await mutate(
            "/account/reset-password",
            "POST",
            { token, newPassword },
        )

        expectStatus(response, 204)
    },
}


/** Общий HTTPS-транспорт для защищённых модулей WebUI. */
export const apiTransport = {
    send,
    mutate,
    csrfToken,
    json: responseJson,
}
