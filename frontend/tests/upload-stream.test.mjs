import test from "node:test"
import assert from "node:assert/strict"
import { uploadStream, chunkHash, validateStreamingDocument, maxUploadBytes } from "../src/upload-stream.ts"

const id = "11111111-2222-4333-8444-555555555555"
const ownerJob = "99999999-2222-4333-8444-555555555555"
const chunkSize = 1024 * 1024
const summary = { id: ownerJob, stage: 1, progress: 0, version: 1, createdAt: "2027-01-02T10:00:00Z", updatedAt: "2027-01-02T10:00:00Z", errorCode: null }

function file() {
    const value = new File([new Uint8Array(chunkSize).fill(1), new Uint8Array(chunkSize).fill(2), Uint8Array.of(3, 4)], "synthetic.txt")
    value.arrayBuffer = () => { throw new Error("whole-file buffering is forbidden") }
    return value
}

function session(value, nextOffset = 0) {
    return { id, fileName: value.name, kind: "analysis", totalBytes: value.size, chunkSize, nextOffset }
}

test("upload reads and sends only bounded slices in sequential order", async () => {
    const value = file()
    let state = session(value)
    const calls = []
    const events = []
    const transport = {
        status: async () => state,
        manifest: async () => [],
        sendChunk: async (_, offset, blob, sha256) => {
            assert.equal(offset, state.nextOffset)
            assert(blob instanceof Blob)
            assert(blob.size <= chunkSize)
            assert.match(sha256, /^[0-9a-f]{64}$/)
            calls.push([offset, blob.size])
            state = { ...state, nextOffset: offset + blob.size }
            return state
        },
        complete: async () => summary,
    }
    const result = await uploadStream(value, state, transport, { onProgress: event => events.push(event) })
    assert.deepEqual(result, summary)
    assert.deepEqual(calls, [[0, chunkSize], [chunkSize, chunkSize], [2 * chunkSize, 2]])
    assert.equal(events.at(-1).confirmedBytes, value.size)
    assert.equal(events.at(-1).phase, "completing")
})

test("resuming verifies saved hashes and does not resend acknowledged prefixes", async () => {
    const value = file()
    let state = session(value, chunkSize)
    const chunks = [{ offset: 0, length: chunkSize, sha256: await chunkHash(value.slice(0, chunkSize)) }]
    const offsets = []
    const transport = {
        status: async () => state,
        manifest: async () => chunks,
        sendChunk: async (_, offset, blob) => {
            offsets.push(offset)
            state = { ...state, nextOffset: offset + blob.size }
            return state
        },
        complete: async () => summary,
    }
    await uploadStream(value, state, transport)
    assert.deepEqual(offsets, [chunkSize, chunkSize * 2])
})

test("resuming rejects a different file prefix even when its size and name match", async () => {
    const value = file()
    const state = session(value, chunkSize)
    const transport = {
        status: async () => state,
        manifest: async () => [{ offset: 0, length: chunkSize, sha256: "0".repeat(64) }],
        sendChunk: async () => { throw new Error("must not send any new bytes") },
        complete: async () => { throw new Error("must not complete") },
    }
    await assert.rejects(() => uploadStream(value, state, transport), /не совпадает/)
})

test("ambiguous response never retries or sends later bytes automatically", async () => {
    const value = file()
    const state = session(value)
    let sends = 0
    const transport = {
        status: async () => state,
        manifest: async () => [],
        sendChunk: async () => { sends++; throw new Error("lost response") },
        complete: async () => { throw new Error("must not complete") },
    }
    await assert.rejects(() => uploadStream(value, state, transport), /lost response/)
    assert.equal(sends, 1)
})

test("pause aborts before sending remaining chunks", async () => {
    const value = file()
    let state = session(value)
    const abort = new AbortController()
    let sends = 0
    const transport = {
        status: async () => state,
        manifest: async () => [],
        sendChunk: async (_, offset, blob) => {
            sends++
            state = { ...state, nextOffset: offset + blob.size }
            return state
        },
        complete: async () => { throw new Error("must not complete") },
    }
    await assert.rejects(() => uploadStream(value, state, transport, {
        signal: abort.signal,
        onProgress: progress => {
            if (progress.confirmedBytes === chunkSize) abort.abort()
        },
    }), error => error.name === "AbortError")
    assert.equal(sends, 1)
})

test("streaming limit uses 1GiB without allocating a file of that size", () => {
    assert.equal(validateStreamingDocument({ name: "large.txt", size: maxUploadBytes }), null)
    assert.notEqual(validateStreamingDocument({ name: "large.txt", size: maxUploadBytes + 1 }), null)
    assert.notEqual(validateStreamingDocument({ name: "bad.exe", size: 2 }), null)
    assert.match(validateStreamingDocument({ name: "legacy.docx", size: 100 }), /4 МиБ/)
})
