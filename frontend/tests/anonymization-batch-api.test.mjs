import test from "node:test"
import assert from "node:assert/strict"
import { batchApi, parseUploadStatus, parseReviewPage, parseReviewText, parseReview, parseMetadata, residualReviewRange } from "../src/anonymization-batch-api.ts"

const id = "11111111-2222-4333-8444-555555555555"
const jobId = "99999999-2222-4333-8444-555555555555"
const summary = { id: jobId, stage: 3, progress: 100, version: 5, createdAt: "2027-01-02T10:00:00Z", updatedAt: "2027-01-02T10:00:00Z", errorCode: null }
const status = { id, fileName: "synthetic.txt", totalBytes: 1024, offset: 0, chunkBytes: 4 * 1024 * 1024, expiresAt: "2027-01-02T11:00:00Z", kind: "analysis", jobId: null, targetVersion: null, completed: false, job: null, chunks: [] }
const review = { revision: 1, version: 7, candidateCount: 123000000, selectedCount: 30, mode: "custom", segmentCount: 300000 }
const item = { id: 21, segmentIndex: 3000, start: 1900044, length: 16, category: 2, selected: true, overlapsSelected: false, preview: "synthetic excerpt", previewStart: 1900029 }
const json = (body, statusCode = 200) => new Response(JSON.stringify(body), { status: statusCode, headers: { "Content-Type": "application/json" } })

function browser(t, handler) {
    const previous = Object.getOwnPropertyDescriptor(globalThis, "location")
    Object.defineProperty(globalThis, "location", { configurable: true, value: { protocol: "https:" } })
    const calls = []
    t.mock.method(globalThis, "fetch", async (path, init) => {
        calls.push({ path, init })
        return await handler(path, init, calls.length)
    })
    t.after(() => previous ? Object.defineProperty(globalThis, "location", previous) : delete globalThis.location)
    return calls
}

test("upload status parse bounds offset, chunk size and manifest", () => {
    const parsed = parseUploadStatus(status)
    assert.equal(parsed.chunkSize, status.chunkBytes)
    assert.equal(parsed.nextOffset, 0)
    assert.throws(() => parseUploadStatus({ ...status, chunkBytes: 1024 * 1024 * 1024 }))
    assert.throws(() => parseUploadStatus({ ...status, offset: 2 }))
})

test("upload manifest normalizes server hex digests for resume verification", () => {
    const parsed = parseUploadStatus({ ...status, offset: 1024, chunks: [{ offset: 0, length: 1024, sha256: "A".repeat(64) }] })
    assert.equal(parsed.chunks[0].sha256, "a".repeat(64))
    assert.throws(() => parseUploadStatus({ ...status, offset: 1024, chunks: [{ offset: 0, length: 1024, sha256: "G".repeat(64) }] }))
})

test("effective upload limits are read before scheduling transfers", async t => {
    const limits = { maxParallelUploads: 3, maxUploadBytes: 2 ** 30, maxStorageBytes: 16 * 2 ** 30 }
    const calls = browser(t, () => json(limits))

    assert.deepEqual(await batchApi.limits(), limits)
    assert.equal(calls[0].path, "/api/anonymization/uploads/limits")
})

test("begin keeps analysis and hiding independent, including an empty selection", async t => {
    const calls = browser(t, path => path === "/api/auth/csrf" ? json({ token: "fresh" }) : json(status))
    await batchApi.begin({
        fileName: "synthetic.txt", totalBytes: 1024, kind: "analysis",
        analyzeCategories: [1, 2], hideCategories: [],
    })
    const body = JSON.parse(calls[1].init.body)
    assert.deepEqual(body.analyzeCategories, [1, 2])
    assert.deepEqual(body.hideCategories, [])
})

test("begin sends only metadata and chunks are raw Blob with fresh CSRF and SHA-256", async t => {
    const calls = browser(t, path => path === "/api/auth/csrf" ? json({ token: "fresh" }) : json(status))
    await batchApi.begin({ fileName: "synthetic.txt", totalBytes: 1024, kind: "analysis" })
    const chunk = new Blob([new Uint8Array(1024)])
    await batchApi.sendChunk(id, 0, chunk, "f".repeat(64))

    assert.equal(calls[1].path, "/api/anonymization/uploads")
    assert.deepEqual(JSON.parse(calls[1].init.body), { fileName: "synthetic.txt", totalBytes: 1024, kind: "analysis", jobId: null, version: null })
    assert.equal(calls[3].path, "/api/anonymization/uploads/" + id + "/chunks/0")
    assert.equal(calls[3].init.method, "PUT")
    assert.equal(calls[3].init.body, chunk)
    assert.equal(new Headers(calls[3].init.headers).get("Content-Type"), "application/octet-stream")
    assert.equal(new Headers(calls[3].init.headers).get("X-Chunk-SHA256"), "f".repeat(64))
    assert.equal(new Headers(calls[3].init.headers).get("X-CSRF-TOKEN"), "fresh")
    assert.equal(new Headers(calls[3].init.headers).get("Content-Length"), null)
})

test("complete returns validated summary and endpoint uses CSRF", async t => {
    const calls = browser(t, path => path === "/api/auth/csrf" ? json({ token: "fresh" }) : json(summary, 202))
    assert.deepEqual(await batchApi.complete(id), summary)
    assert.equal(calls[1].path, "/api/anonymization/uploads/" + id + "/complete")
    assert.equal(calls[1].init.method, "POST")
})

test("residual metadata keeps an exact stable finding range after new manual additions", () => {
    const value = { summary, fileName: "synthetic.txt", hasExport: false, hasRestore: false, canRestore: false, restoreCount: 0, supportsPagedReview: true, review }
    assert.equal(residualReviewRange(parseMetadata(value)), null)
    const residual = { ...value, residualReviewAddedCount: 5, residualReviewStartId: 122999990, residualIssuesTruncated: true }
    assert.deepEqual(residualReviewRange(parseMetadata(residual)), { start: 122999990, end: 122999995 })
    assert.deepEqual(residualReviewRange(parseMetadata({ ...residual, review: { ...review, candidateCount: 123000003 } })), { start: 122999990, end: 122999995 })
    assert.deepEqual(residualReviewRange(parseMetadata({ ...residual, residualReviewStartId: 0 })), { start: 0, end: 5 })
    assert.equal(residualReviewRange(parseMetadata({ ...residual, residualReviewStartId: null })), null)
    assert.throws(() => parseMetadata({ ...residual, residualReviewStartId: 123000000 }))
    assert.throws(() => parseMetadata({ ...residual, residualReviewAddedCount: -1 }))
    assert.throws(() => parseMetadata({ ...residual, residualIssuesTruncated: "true" }))
})

test("server review pages accept many counts without allocating candidates", () => {
    const page = { items: [item], nextCursor: 22, totalCount: review.candidateCount, review }
    assert.deepEqual(parseReviewPage(page), page)
    assert.throws(() => parseReviewPage({ ...page, items: Array.from({ length: 51 }, (_, index) => ({ ...item, id: index })) }))
    assert.throws(() => parseReviewPage({ ...page, review: { ...review, selectedCount: review.candidateCount + 1 } }))
    assert.throws(() => parseReviewPage({ ...page, items: [{ ...item, category: 99 }] }))
})

test("page and text requests are bounded and use server revision/cursor", async t => {
    const calls = browser(t, path => path.includes("/findings?") ?
        json({ items: [item], nextCursor: null, totalCount: 1, review }) :
        json({ index: item.segmentIndex, start: 1900000, text: "excerpt", totalLength: 3000000 }))
    await batchApi.findings(jobId, { revision: 1, cursor: 15, filter: "selected", segmentIndex: 3000 })
    await batchApi.text(jobId, 3000, 1900000, 1)
    assert.match(calls[0].path, /\/review\/findings\?/)
    const query = new URL("https://fixture.test" + calls[0].path).searchParams
    assert.equal(query.get("cursor"), "15")
    assert.equal(query.get("limit"), "50")
    assert.equal(query.get("filter"), "selected")
    assert.equal(query.get("revision"), "1")
    const textQuery = new URL("https://fixture.test" + calls[1].path).searchParams
    assert.equal(textQuery.get("length"), "16384")
    assert.equal(textQuery.get("start"), "1900000")
    assert.throws(() => parseReviewText({ index: 0, start: 0, text: "x".repeat(16500), totalLength: 20000 }))
})

test("select-all and export submit only tiny server-side commands, not candidate arrays", async t => {
    const calls = browser(t, path => path === "/api/auth/csrf" ? json({ token: "fresh" }) :
        path.endsWith("/selection") ? json(review) : json(summary, 202))
    await batchApi.select(jobId, review, { mode: "all" }, id)
    await batchApi.export(jobId, summary.version, review)
    assert.deepEqual(JSON.parse(calls[1].init.body), { requestId: id, revision: 1, version: 7, mode: "all", changes: null, category: null, categorySelected: null })
    assert.deepEqual(JSON.parse(calls[3].init.body), { version: 5, reviewRevision: 1, selectionVersion: 7 })
    assert.equal(batchApi.downloadHref(jobId, "export"), "/api/anonymization/jobs/" + jobId + "/artifacts/export")
    assert.throws(() => batchApi.downloadHref(jobId, "../private"))
})

test("category command applies the selection across all pages", async t => {
    const calls = browser(t, path => path === "/api/auth/csrf" ? json({ token: "fresh" }) : json(review))
    await batchApi.select(jobId, review, { category: 21, categorySelected: false }, id)
    assert.deepEqual(JSON.parse(calls[1].init.body), { requestId: id, revision: 1, version: 7, mode: null, changes: null, category: 21, categorySelected: false })
})
test("category dictionary accepts enum names and numeric keys without losing server counts", () => {
    const current = parseReview({ ...review, categorySelections: { Person: false, "2": true }, categoryCounts: { Email: 100, "21": 7 }, categorySelectedCounts: { Email: 20, "21": 3 } })
    assert.deepEqual(current.categorySelections, { 2: true, 21: false })
    assert.deepEqual(current.categoryCounts, { 2: 100, 21: 7 })
    assert.deepEqual(current.categorySelectedCounts, { 2: 20, 21: 3 })
    assert.throws(() => parseReview({ ...review, categoryCounts: { Person: 7 }, categorySelectedCounts: { Person: 8 } }))
    assert.throws(() => parseReview({ ...review, categorySelections: { Person: false, "21": true } }))
})
test("begin rejects unexpected upload target returned by server", async t => {
    browser(t, path => path === "/api/auth/csrf" ? json({ token: "fresh" }) : json(status))
    await assert.rejects(() => batchApi.begin({ kind: "restore", fileName: "synthetic.txt", totalBytes: 1024, jobId, version: 1 }))
})