import test from "node:test"
import assert from "node:assert/strict"
import { ApiProblem, identityApi } from "../src/identity-api.ts"

const account = {
    email: "alice@example.test",
    username: "alice",
    password: " a strong password ",
    firstName: "Alice",
    lastName: "Example",
    patronymic: null,
}
const profile = {
    id: "11111111-2222-4333-8444-555555555555",
    email: account.email,
    role: "User",
}
const session = {
    sessionId: "99999999-2222-4333-8444-555555555555",
    isCurrent: true,
    createdAtUtc: "2027-01-01T10:00:00Z",
    expiresAtUtc: "2027-01-02T10:00:00Z",
    lastActivityAtUtc: null,
    ipAddress: null,
    userAgent: null,
}
const csrfPath = "/api/auth/csrf"
const json = (body, status = 200) =>
    new Response(JSON.stringify(body), {
        status,
        headers: { "Content-Type": "application/json" },
    })
const empty = status => new Response(null, { status })

function browser(t, handler, protocol = "https:") {
    const previousLocation = Object.getOwnPropertyDescriptor(globalThis, "location")
    Object.defineProperty(globalThis, "location", {
        configurable: true,
        value: { protocol },
    })

    const calls = []
    t.mock.method(globalThis, "fetch", async (path, init) => {
        calls.push({ path, init })
        return await handler(path, init, calls.length)
    })
    t.after(() => {
        if (previousLocation) {
            Object.defineProperty(globalThis, "location", previousLocation)
        } else {
            delete globalThis.location
        }
    })
    return calls
}

const readCases = [
    ["me", [], "/api/auth/me", profile],
    ["sessions", [], "/api/auth/sessions", [session]],
    ["userSessions", [profile.id], `/api/auth/users/${profile.id}/sessions`, [session]],
]
for (const [method, args, path, body] of readCases) {
    test(`${method}: GET as same origin without CSRF`, async t => {
        const calls = browser(t, () => json(body))

        assert.deepEqual(await identityApi[method](...args), body)
        assert.equal(calls.length, 1)
        assert.equal(calls[0].path, path)
        assert.equal(calls[0].init.method, "GET")
        assert.equal(calls[0].init.credentials, "same-origin")
        assert.equal(calls[0].init.cache, "no-store")
        assert.equal(calls[0].init.redirect, "error")
        assert.equal(new Headers(calls[0].init.headers).get("X-CSRF-TOKEN"), null)
    })
}

const mutationCases = [
    ["login", [account.email, account.password], "POST", "/api/auth/login",
        { email: account.email, password: account.password }, 200, profile],
    ["register", [account], "POST", "/api/auth/register", account, 201, profile],
    ["setup", [account, "unique-setup-secret"], "POST", "/api/auth/setup",
        { ...account, setupSecret: "unique-setup-secret" }, 201, profile],
    ["changePassword", ["old- secret", "new- secret"], "POST", "/api/auth/change-password",
        { currentPassword: "old- secret", newPassword: "new- secret" }, 204],
    ["logout", [], "POST", "/api/auth/logout", undefined, 204],
    ["logoutOtherSessions", [], "POST", "/api/auth/logout-other-sessions", undefined, 204],
    ["logoutAll", [], "POST", "/api/auth/logout-all", undefined, 204],
    ["revokeSession", [session.sessionId], "DELETE", `/api/auth/sessions/${session.sessionId}`,
        undefined, 204],
    ["createUser", [account, "Admin"], "POST", "/api/auth/users",
        { ...account, role: "Admin" }, 201, { ...profile, role: "Admin" }],
    ["revokeUserSession", [profile.id, session.sessionId], "DELETE",
        `/api/auth/users/${profile.id}/sessions/${session.sessionId}`, undefined, 204],
    ["revokeUserSessions", [profile.id], "DELETE", `/api/auth/users/${profile.id}/sessions`,
        undefined, 204],
    ["requestEmailConfirmation", [account.email], "POST", "/account/confirm-email/request",
        { email: account.email }, 202],
    ["confirmEmail", ["one-time+token"], "POST", "/account/confirm-email",
        { token: "one-time+token" }, 204],
    ["requestPasswordReset", [account.email], "POST", "/account/reset-password/request",
        { email: account.email }, 202],
    ["resetPassword", ["one-time+token", "new secret"], "POST", "/account/reset-password",
        { token: "one-time+token", newPassword: "new secret" }, 204],
]
for (const [method, args, verb, path, payload, status, result] of mutationCases) {
    test(`${method}: fetches CSRF before mutation and uses body only`, async t => {
        const calls = browser(t, (_, __, call) =>
            call === 1 ? json({ token: "fresh-token" }) :
                result === undefined ? empty(status) : json(result, status))

        assert.deepEqual(await identityApi[method](...args), result)
        assert.equal(calls.length, 2)
        assert.equal(calls[0].path, csrfPath)
        assert.equal(calls[0].init.method, "GET")
        assert.equal(calls[1].path, path)
        assert.equal(calls[1].init.method, verb)

        for (const { init } of calls) {
            assert.equal(init.credentials, "same-origin")
            assert.equal(init.cache, "no-store")
            assert.equal(init.redirect, "error")
        }

        const headers = new Headers(calls[1].init.headers)
        assert.equal(headers.get("X-CSRF-TOKEN"), "fresh-token")
        if (payload === undefined) {
            assert.equal(calls[1].init.body, undefined)
        } else {
            assert.match(headers.get("Content-Type"), /^application\/json/)
            assert.deepEqual(JSON.parse(calls[1].init.body), payload)
        }
    })
}

test("fresh CSRF token for each mutation; no stored token", async t => {
    const calls = browser(t, (path, _, call) =>
        path === csrfPath ? json({ token: `token-${call}` }) : empty(204))

    await identityApi.logoutOtherSessions()
    await identityApi.logoutAll()

    assert.deepEqual(calls.map(c => c.path), [
        csrfPath, "/api/auth/logout-other-sessions", csrfPath, "/api/auth/logout-all",
    ])
    assert.equal(new Headers(calls[1].init.headers).get("X-CSRF-TOKEN"), "token-1")
    assert.equal(new Headers(calls[3].init.headers).get("X-CSRF-TOKEN"), "token-3")
})

test("HTTP request refused without sending credentials or token", async t => {
    const calls = browser(t, () => { throw Error("Unexpected request") }, "http:")

    await assert.rejects(() => identityApi.login(account.email, account.password), error =>
        error instanceof ApiProblem && error.code === "client.https_required")
    assert.equal(calls.length, 0)
})

test("CSRF response must contain valid token; no mutation on error", async t => {
    const calls = browser(t, () => json({ token: "" }))

    await assert.rejects(() => identityApi.logout(), error =>
        error instanceof ApiProblem && error.code === "client.invalid_response")
    assert.equal(calls.length, 1)
})

test("CSRF refusal exposes safe ProblemDetails, no mutation or retry", async t => {
    const calls = browser(t, () => json({
        title: "Не удалось подтвердить подлинность запроса.",
        code: "identity.csrf_rejected",
        detail: "internal stack or secret",
    }, 403))

    await assert.rejects(() => identityApi.logout(), error => {
        assert.ok(error instanceof ApiProblem)
        assert.equal(error.status, 403)
        assert.equal(error.code, "identity.csrf_rejected")
        assert.equal(error.message, "Не удалось подтвердить подлинность запроса.")
        assert.ok(!JSON.stringify(error).includes("internal stack"))
        return true
    })
    assert.equal(calls.length, 1)
})

test("validation returns field messages; mutation is never repeated", async t => {
    const calls = browser(t, (_, __, call) => call === 1
        ? json({ token: "token" }) : json({
            title: "Проверьте введённые данные.",
            code: "pipeline.validation_failed",
            errors: { Email: ["Некорректный адрес"], Password: ["Слишком короткий пароль"] },
        }, 400))

    await assert.rejects(() => identityApi.register(account), error => {
        assert.ok(error instanceof ApiProblem)
        assert.equal(error.code, "pipeline.validation_failed")
        assert.deepEqual({ ...error.errors }, {
            Email: ["Некорректный адрес"],
            Password: ["Слишком короткий пароль"],
        })
        return true
    })
    assert.equal(calls.length, 2)
})

test("empty invalid-email-link error handled without JSON parser failure", async t => {
    const calls = browser(t, (_, __, call) =>
        call === 1 ? json({ token: "token" }) : empty(400))

    await assert.rejects(() => identityApi.confirmEmail("secret"), error =>
        error instanceof ApiProblem && error.status === 400)
    assert.equal(calls.length, 2)
})

test("server-side 500 presents generic message, not internal details", async t => {
    browser(t, () => json({
        title: "ConnectionString=secret",
        code: "database_failure",
        errors: { Password: ["do not expose"] },
    }, 500))

    await assert.rejects(() => identityApi.me(), error => {
        assert.ok(error instanceof ApiProblem)
        assert.equal(error.status, 500)
        assert.equal(error.code, undefined)
        assert.ok(!error.message.includes("ConnectionString"))
        assert.deepEqual({ ...error.errors }, {})
        return true
    })
})

test("network failure hides request contents and does not retry unknown outcome", async t => {
    const calls = browser(t, (_, __, call) => {
        if (call === 1) return json({ token: "token" })
        throw Error("internal: request password included")
    })

    await assert.rejects(() => identityApi.login(account.email, account.password), error =>
        error instanceof ApiProblem && error.code === "client.network_error" &&
        !error.message.includes("password included"))
    assert.equal(calls.length, 2)
})

test("API returning wrong successful response cannot be interpreted as authenticated", async t => {
    browser(t, () => json({ email: account.email }))

    await assert.rejects(() => identityApi.me(), error =>
        error instanceof ApiProblem && error.code === "client.invalid_response")
})

test("route IDs cannot escape a path or include query/fragment", async t => {
    const calls = browser(t, () => { throw Error("Unexpected request") })

    await assert.rejects(() => identityApi.revokeSession("../?secret"), error =>
        error instanceof ApiProblem && error.code === "client.invalid_identifier")
    assert.equal(calls.length, 0)
})
