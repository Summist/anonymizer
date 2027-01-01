import test from "node:test"
import assert from "node:assert/strict"
import { resolveRoute, visualRoute } from "../src/routes.ts"

test("recognizes each real UI route and the home page", () => {
    for (const route of ["login", "register", "setup", "account", "anonymization", "forgot-password", "request-confirmation"]) {
        assert.equal(resolveRoute("/", "#/" + route), route)
    }
    assert.equal(resolveRoute("/", ""), "home")
    assert.equal(resolveRoute("/", "#/"), "home")
})

test("unknown paths and hashes render 404 rather than home", () => {
    assert.equal(resolveRoute("/", "#/missing"), "not-found")
    assert.equal(resolveRoute("/missing", ""), "not-found")
    assert.equal(resolveRoute("/missing", "#/login"), "not-found")
})

test("setup has a distinct model; account and 404 do not mount one", () => {
    assert.equal(visualRoute("setup"), "setup")
    assert.equal(visualRoute("forgot-password"), "login")
    assert.equal(visualRoute("request-confirmation"), "login")
    assert.equal(visualRoute("account"), null)
    assert.equal(visualRoute("anonymization"), null)
    assert.equal(visualRoute("not-found"), null)
})
