import test from "node:test"
import assert from "node:assert/strict"
import {
    Stage,
    canReview,
    mergeProgress,
    parseProgress,
    progressPresentation,
    selectionKey,
    defaultSelections,
    toggleSelection,
    validSelection,
    parseDetail,
    textPreview,
    validateDocument,
    workflowErrorMessage,
} from "../src/anonymization-model.ts"
import { anonymizationApi } from "../src/anonymization-api.ts"

const id = "11111111-2222-4333-8444-555555555555"
const summary = {
    id,
    stage: Stage.Review,
    progress: 100,
    version: 5,
    createdAt: "2027-01-01T10:00:00Z",
    updatedAt: "2027-01-01T10:01:00Z",
    errorCode: null,
}
const segment = { index: 0, text: "😀 abc@example.test 123" }
const wide = { segmentIndex: 0, start: 3, length: 16, category: 2 }
const narrow = { segmentIndex: 0, start: 3, length: 3, category: 21 }
const other = { segmentIndex: 0, start: 20, length: 3, category: 1 }

test("review selections are deterministic and never overlap", () => {
    const selected = defaultSelections([narrow, other, wide, wide])
    assert.deepEqual(selected, [wide, other])
    assert.deepEqual(toggleSelection(selected, narrow, true), [other, narrow])
    assert.deepEqual(toggleSelection(selected, wide, false), [other])
    assert.notEqual(selectionKey(wide), selectionKey(narrow))
})

test("manual ranges validate exact UTF-16 boundaries and supported categories", () => {
    assert.equal(validSelection({ segmentIndex: 0, start: 0, length: 2, category: 21 }, segment), true)
    assert.equal(validSelection({ segmentIndex: 0, start: 0, length: 1, category: 21 }, segment), false)
    assert.equal(validSelection({ segmentIndex: 0, start: 1, length: 2, category: 21 }, segment), false)
    assert.equal(validSelection({ ...other, length: 99 }, segment), false)
    assert.equal(validSelection({ ...other, category: 24 }, segment), false)
})

test("progress accepts only newer versions of the same job", () => {
    const update = { id, stage: Stage.Exporting, version: 6, progress: 63, errorCode: null }
    assert.equal(mergeProgress(summary, { ...update, version: 4 }), summary)
    assert.equal(mergeProgress(summary, { ...update, id: "99999999-2222-4333-8444-555555555555" }), summary)
    assert.deepEqual(mergeProgress(summary, update), { ...summary, ...update })
})

test("live telemetry validates phase, bounded counters and unknown total", () => {
    const update = { id, stage: Stage.Scanning, progress: 10, version: 6, errorCode: null }
    const metrics = { phase: "scan", processed: 17000, total: null }
    assert.deepEqual(parseProgress({ ...update, metrics }), { ...update, metrics })
    assert.deepEqual(parseProgress({ ...update, metrics: null }), update)
    assert.throws(() => parseProgress({ ...update, metrics: { ...metrics, total: 16999 } }))
    assert.throws(() => parseProgress({ ...update, metrics: { ...metrics, processed: -1 } }))
    assert.throws(() => parseProgress({ ...update, metrics: { ...metrics, phase: "unsupported" } }))
})

test("same version HTTP fallback preserves live counters but later checkpoints clear stale data", () => {
    const active = { ...summary, stage: Stage.Scanning, version: 6, progress: 10, metrics: { phase: "scan", processed: 12, total: null } }
    const { metrics, ...withoutMetrics } = active
    assert.deepEqual(mergeProgress(active, withoutMetrics), active)
    assert.deepEqual(mergeProgress(active, { ...withoutMetrics, metrics: { ...metrics, processed: 8 } }), active)
    assert.deepEqual(mergeProgress(active, { ...withoutMetrics, metrics: { ...metrics, processed: 18 } }).metrics.processed, 18)
    assert.equal(mergeProgress(active, { ...withoutMetrics, version: 7, progress: 15 }).metrics, undefined)
    assert.equal(mergeProgress(active, { ...withoutMetrics, stage: Stage.Review, version: 9, progress: 100, metrics }).metrics, undefined)
})

test("queue and AV remain indeterminate while measured work shows real server percentage", () => {
    const active = { ...summary, stage: Stage.Scanning, progress: 10 }
    assert.equal(progressPresentation({ ...active, stage: Stage.Queued }).percentage, null)
    assert.equal(progressPresentation({ ...active, progress: 0 }).determinate, false)
    assert.equal(progressPresentation({ ...active, metrics: { phase: "malware", processed: 999, total: 999 } }).determinate, false)
    assert.equal(progressPresentation({ ...active, metrics: { phase: "scan", processed: 123, total: null } }).determinate, false)
    assert.equal(progressPresentation({ ...active, metrics: { phase: "scan", processed: 123, total: 456 } }).determinate, true)
    assert.equal(progressPresentation({ ...active, metrics: { phase: "scan", processed: 123, total: 456 } }).percentage, 10)
})

test("XLSX pre-count stays indeterminate before measured detector progress", () => {
    const update = { id, stage: Stage.Scanning, progress: 10, version: 6, errorCode: null }
    const counting = parseProgress({ ...update, metrics: { phase: "count", processed: 20000, total: null } })
    const preCount = progressPresentation(counting)
    assert.equal(preCount.label, "Подсчитываем фрагменты")
    assert.equal(preCount.determinate, false)
    assert.equal(preCount.percentage, null)
    assert.equal(preCount.metrics.processed, 20000)
    const measured = parseProgress({ ...update, metrics: { phase: "scan", processed: 0, total: 25000 } })
    const merged = mergeProgress({ ...summary, ...counting }, measured)
    const scanning = progressPresentation(merged)
    assert.equal(scanning.label, "Поиск чувствительных данных")
    assert.equal(scanning.determinate, true)
    assert.equal(scanning.metrics.total, 25000)
    assert.equal(scanning.percentage, 10)
    assert.equal(progressPresentation({ ...merged, progress: 43 }).percentage, 43)
})

test("detail parser rejects unknown categories, duplicate segment indexes and bad ranges", () => {
    const detail = {
        summary,
        fileName: "example.txt",
        segments: [segment],
        findings: [wide, other],
        hasExport: false,
        hasRestore: false,
    }
    assert.deepEqual(parseDetail(detail), detail)
    assert.throws(() => parseDetail({ ...detail, segments: [segment, segment] }))
    assert.throws(() => parseDetail({ ...detail, findings: [{ ...narrow, start: 1 }] }))
    assert.throws(() => parseDetail({ ...detail, findings: [{ ...other, category: 99 }] }))
})

test("file validation permits only supported formats and at most 4 MiB", () => {
    assert.equal(validateDocument(new File(["example"], "TEST.DOCX")), null)
    assert.notEqual(validateDocument(new File(["example"], "unsafe.docm")), null)
    assert.notEqual(validateDocument(new File([], "example.txt")), null)
    assert.notEqual(validateDocument(new File([new Uint8Array(4 * 1024 * 1024 + 1)], "example.txt")), null)
})

function browser(t, handler, protocol = "https:") {
    const previous = Object.getOwnPropertyDescriptor(globalThis, "location")
    Object.defineProperty(globalThis, "location", { configurable: true, value: { protocol } })
    const calls = []
    t.mock.method(globalThis, "fetch", async (path, init) => {
        calls.push({ path, init })
        return await handler(path, init, calls.length)
    })
    t.after(() => previous ? Object.defineProperty(globalThis, "location", previous) : delete globalThis.location)
    return calls
}

const json = (body, status = 200) =>
    new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } })

test("upload and restore transport fresh csrf and multipart without manual content type", async t => {
    const calls = browser(t, (path, _, call) =>
        path === "/api/auth/csrf" ? json({ token: "fresh-" + call }) : json(summary, 202))
    const file = new File(["example"], "example.txt", { type: "text/plain" })
    await anonymizationApi.create(file)
    await anonymizationApi.restore(id, 5, file)
    assert.equal(calls.length, 4)
    for (const [index, path] of [[1, "/api/anonymization/jobs"], [3, "/api/anonymization/jobs/" + id + "/restore"]]) {
        assert.equal(calls[index].path, path)
        assert.equal(calls[index].init.credentials, "same-origin")
        assert.equal(calls[index].init.cache, "no-store")
        assert.equal(calls[index].init.redirect, "error")
        const headers = new Headers(calls[index].init.headers)
        assert.equal(headers.get("Content-Type"), null)
        assert.equal(headers.get("X-CSRF-TOKEN"), "fresh-" + index)
        assert.equal(calls[index].init.body.get("file").name, "example.txt")
    }
    assert.equal(calls[3].init.body.get("version"), "5")
})

test("create sends analysis and explicit empty hiding lists in multipart", async t => {
    const calls = browser(t, (_, __, call) => call === 1 ? json({ token: "fresh" }) : json(summary, 202))
    const file = new File(["example"], "example.txt", { type: "text/plain" })
    await anonymizationApi.create(file, { analyzeCategories: [1, 2], hideCategories: [] })

    assert.equal(calls[1].init.body.get("analyzeCategories"), "[1,2]")
    assert.equal(calls[1].init.body.get("hideCategories"), "[]")
})

test("export posts exact version and validated selection body", async t => {
    const calls = browser(t, (_, __, call) => call === 1 ? json({ token: "fresh" }) : json(summary, 202))
    await anonymizationApi.export(id, 5, [wide, other])
    assert.equal(calls[1].path, "/api/anonymization/jobs/" + id + "/export")
    assert.deepEqual(JSON.parse(calls[1].init.body), { version: 5, selections: [wide, other] })
})

test("list, detail, and download use same origin no-store GET", async t => {
    const detail = { summary, fileName: "example.txt", segments: [segment], findings: [wide], hasExport: true, hasRestore: false }
    const calls = browser(t, (_, __, call) => call === 1 ? json([summary]) : call === 2 ? json(detail) :
        new Response("export result", { headers: { "Content-Type": "application/octet-stream", "Content-Disposition": 'attachment; filename="example.txt"' } }))
    assert.deepEqual(await anonymizationApi.list(), [summary])
    assert.deepEqual(await anonymizationApi.get(id), detail)
    const result = await anonymizationApi.download(id, "export")
    assert.equal(await result.blob.text(), "export result")
    assert.equal(result.fileName, "example.txt")
    assert.deepEqual(calls.map(call => call.init.method), ["GET", "GET", "GET"])
})

test("HTTP is refused and malformed responses cannot masquerade as success", async t => {
    const calls = browser(t, () => { throw Error("Unexpected network request") }, "http:")
    await assert.rejects(() => anonymizationApi.list(), error => error.code === "client.https_required")
    assert.equal(calls.length, 0)
})

test("malformed list and invalid id fail closed", async t => {
    const calls = browser(t, () => json([{ ...summary, progress: 500 }]))
    await assert.rejects(() => anonymizationApi.list())
    await assert.rejects(() => anonymizationApi.get("../private"))
    assert.equal(calls.length, 1)
})

test("textarea newline normalization preserves original UTF-16 offsets", () => {
    const source = "A\r\n😀B\rC\r\nD"
    const preview = textPreview(source)
    assert.equal(preview.text, "A\n😀B\nC\nD")
    const from = preview.toOriginal(2)
    const to = preview.toOriginal(4)
    assert.equal(source.slice(from, to), "😀")
    assert.equal(preview.toOriginal(preview.text.length), source.length)
    assert.equal(preview.toDisplay(source.indexOf("D")), preview.text.indexOf("D"))
})
test("job mutation rejects mismatched IDs, download rejects unexpected target", async t => {
    const calls = browser(t, (_, __, call) => call === 1 ? json({ token: "fresh" }) :
        json({ ...summary, id: "99999999-2222-4333-8444-555555555555" }, 202))
    await assert.rejects(() => anonymizationApi.export(id, 5, [wide]), error => error.code === "client.invalid_response")
    await assert.rejects(() => anonymizationApi.download(id, "../private"), error => error.code === "client.invalid_result")
    assert.equal(calls.length, 2)
})

test("residual safety failures explain why the result was not published", () => {
    assert.match(workflowErrorMessage("anonymization.residual_candidates"), /файл не опубликован/)
    assert.match(workflowErrorMessage("anonymization.residual_review_required"), /Проверьте/)
    assert.match(workflowErrorMessage("anonymization.residual_limit"), /не опубликован/)
    assert.match(workflowErrorMessage("anonymization.residual_selection_conflict"), /пересекающиеся диапазоны/)
    assert.match(workflowErrorMessage("anonymization.review_required"), /этапе проверки/)
    assert.equal(canReview(Stage.NeedsReview), true)
    assert.equal(canReview(Stage.Failed), false)
})

test("known server error codes map to safe, actionable messages", () => {
    assert.match(workflowErrorMessage("anonymization.restore_revision_limit"), /3/)
    assert.equal(workflowErrorMessage("unknown.code"), undefined)
    assert.equal(workflowErrorMessage("__proto__"), undefined)
})
test("detail retains prior review choices, including an explicit empty review", () => {
    const detail = {
        summary,
        fileName: "example.txt",
        segments: [segment],
        findings: [wide, narrow, other],
        hasExport: false,
        hasRestore: false,
        selections: [],
        canRestore: false,
        restoreCount: 0,
    }
    assert.deepEqual(parseDetail(detail), detail)
    assert.deepEqual(parseDetail({ ...detail, selections: [other] }).selections, [other])
    assert.equal(parseDetail({ ...detail, selections: null }).selections, null)
    assert.throws(() => parseDetail({ ...detail, selections: [wide, narrow] }))
    assert.throws(() => parseDetail({ ...detail, restoreCount: 4 }))
})