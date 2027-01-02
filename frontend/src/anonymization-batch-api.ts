import { ApiProblem, apiTransport } from "./identity-api.ts"
import {
    guidPattern,
    isCategory,
    parseSummary,
    type EntityCategory,
    type WorkflowSummary,
} from "./anonymization-model.ts"
import {
    minChunkBytes,
    maxChunkBytes,
    maxUploadBytes,
    type AnalysisOptions,
    type UploadLimits,
    type ChunkTransport,
    type UploadChunk,
    type UploadKind,
    type UploadSession,
} from "./upload-stream.ts"

const jobs = "/api/anonymization/jobs"
const uploads = "/api/anonymization/uploads"
export const reviewPageSize = 50
export const reviewTextLength = 16_384

export type ReviewState = {
    revision: number
    version: number
    candidateCount: number
    selectedCount: number
    mode: "all" | "none" | "custom"
    segmentCount: number
    categorySelections?: Partial<Record<EntityCategory, boolean>> | null
    categoryCounts?: Partial<Record<EntityCategory, number>> | null
    categorySelectedCounts?: Partial<Record<EntityCategory, number>> | null
}

export type BatchMetadata = {
    summary: WorkflowSummary
    fileName: string
    hasExport: boolean
    hasRestore: boolean
    canRestore: boolean
    restoreCount: number
    supportsPagedReview: boolean
    review: ReviewState | null
    residualReviewAddedCount?: number
    residualIssuesTruncated?: boolean
    residualReviewStartId?: number | null
}

export type ResidualReviewRange = { start: number; end: number }

/** Диапазон новых предложений остаётся стабильным после добавления ручных находок. */
export function residualReviewRange(metadata: BatchMetadata): ResidualReviewRange | null {
    const start = metadata.residualReviewStartId
    const count = metadata.residualReviewAddedCount

    if (start === null || start === undefined || !count) {
        return null
    }

    return { start, end: start + count }
}

export type ReviewItem = {
    id: number
    segmentIndex: number
    start: number
    length: number
    category: EntityCategory
    selected: boolean
    overlapsSelected: boolean
    preview: string
    previewStart: number
}

export type ReviewPage = {
    items: ReviewItem[]
    nextCursor: number | null
    totalCount: number
    review: ReviewState
}

export type SegmentInfo = { index: number; length: number }

export type SegmentPage = {
    items: SegmentInfo[]
    nextCursor: number | null
    totalCount: number
    review: ReviewState
}

export type ReviewText = {
    index: number
    start: number
    text: string
    totalLength: number
}

export type ReviewFilter = {
    revision: number
    cursor?: number | null
    filter: "all" | "selected" | "unselected"
    segmentIndex?: number | null
    category?: EntityCategory | null
}

export type SelectionChange = { id: number; selected: boolean }

type SelectionCommand = { mode: "all" | "none" } | { changes: SelectionChange[] } | { category: EntityCategory; categorySelected: boolean }

type BeginUpload = Partial<AnalysisOptions> & {
    fileName: string
    totalBytes: number
    kind: UploadKind
    jobId?: string
    version?: number
}

function malformed(): never {
    throw new ApiProblem(0, "Некорректный ответ Anonymization.", "client.invalid_response")
}

function invalidArgument(message: string): never {
    throw new ApiProblem(0, message, "client.invalid_argument")
}

function object(value: unknown): Record<string, unknown> {
    if (typeof value !== "object" || value === null || Array.isArray(value)) {
        return malformed()
    }

    return value as Record<string, unknown>
}

function number(value: unknown): value is number {
    return typeof value === "number" && Number.isSafeInteger(value) && value >= 0
}

function checkNumber(value: unknown): number {
    if (!number(value)) {
        return malformed()
    }

    return value
}

function argumentNumber(value: number): number {
    if (!number(value)) {
        return invalidArgument("Некорректное числовое значение.")
    }

    return value
}

function pathId(id: string): string {
    if (!guidPattern.test(id)) {
        return invalidArgument("Некорректный идентификатор.")
    }

    return id
}

function jobPath(id: string): string {
    return jobs + "/" + pathId(id)
}

function uploadPath(id: string): string {
    return uploads + "/" + pathId(id)
}

function nullableCursor(data: unknown): number | null {
    if (data === null) {
        return null
    }

    return checkNumber(data)
}

function query(values: Record<string, number | string | null | undefined>): string {
    const result = new URLSearchParams()

    for (const [key, value] of Object.entries(values)) {
        if (value !== undefined && value !== null) {
            result.set(key, String(value))
        }
    }

    return "?" + result.toString()
}

export function parseUploadStatus(value: unknown): UploadSession {
    const data = object(value)

    if (typeof data.id !== "string" || !guidPattern.test(data.id) ||
        typeof data.fileName !== "string" || !data.fileName ||
        !number(data.totalBytes) || data.totalBytes === 0 || data.totalBytes > maxUploadBytes ||
        !number(data.offset) || data.offset > data.totalBytes ||
        !number(data.chunkBytes) || data.chunkBytes < minChunkBytes || data.chunkBytes > maxChunkBytes ||
        (data.offset !== data.totalBytes && data.offset % data.chunkBytes !== 0) ||
        typeof data.expiresAt !== "string" || !Number.isFinite(Date.parse(data.expiresAt)) ||
        (data.kind !== "analysis" && data.kind !== "restore") ||
        !(data.jobId === null || (typeof data.jobId === "string" && guidPattern.test(data.jobId))) ||
        !(data.targetVersion === null || number(data.targetVersion)) ||
        typeof data.completed !== "boolean" ||
        !Array.isArray(data.chunks) || data.chunks.length > Math.ceil(data.totalBytes / data.chunkBytes)) {
        return malformed()
    }

    const chunks: UploadChunk[] = data.chunks.map(value => {
        const chunk = object(value)

        if (!number(chunk.offset) || !number(chunk.length) || !chunk.length ||
            typeof chunk.sha256 !== "string" || !/^[0-9a-f]{64}$/i.test(chunk.sha256)) {
            return malformed()
        }

        return { offset: chunk.offset, length: chunk.length, sha256: chunk.sha256.toLowerCase() }
    })

    const job = data.job === null ? null : parseSummary(data.job)

    if (data.completed && !job) {
        return malformed()
    }

    let offset = 0

    for (const chunk of chunks) {
        const length = Math.min(data.chunkBytes, data.totalBytes - offset)

        if (chunk.offset !== offset || chunk.length !== length) {
            return malformed()
        }

        offset += chunk.length
    }

    if (!data.completed && offset !== data.offset) {
        return malformed()
    }

    return {
        id: data.id,
        kind: data.kind,
        fileName: data.fileName,
        totalBytes: data.totalBytes,
        nextOffset: data.offset,
        chunkSize: data.chunkBytes,
        expiresAt: data.expiresAt,
        jobId: data.jobId,
        completed: data.completed,
        job,
        chunks,
    }
}


const categoryNames = [
    "Phone", "Email", "Inn", "Snils", "Ogrn", "Ogrnip", "Passport", "BankAccount",
    "Bik", "BankCard", "DateOfBirth", "IpAddress", "DocumentNumber", "Vehicle",
    "OrgCode", "Date", "Secret", "CloudLink", "Cadastral", "Login", "Person", "Organization", "Address",
]

function categoryMap<T>(value: unknown, valid: (item: unknown) => item is T): Partial<Record<EntityCategory, T>> | null | undefined {
    if (value === undefined || value === null) {
        return value
    }

    const data = object(value)
    const result: Partial<Record<EntityCategory, T>> = {}

    if (Object.keys(data).length > categoryNames.length) {
        return malformed()
    }

    for (const [key, item] of Object.entries(data)) {
        const numeric = /^\d+$/.test(key) ? Number(key) : categoryNames.findIndex(name => name.toLowerCase() === key.toLowerCase()) + 1

        if (!isCategory(numeric) || !valid(item) || Object.hasOwn(result, numeric)) {
            return malformed()
        }

        result[numeric] = item
    }

    return result
}
export function parseReview(value: unknown): ReviewState {
    const data = object(value)

    const candidateCount = checkNumber(data.candidateCount)
    const selectedCount = checkNumber(data.selectedCount)
    const categorySelections = categoryMap(data.categorySelections, (value): value is boolean => typeof value === "boolean")
    const categoryCounts = categoryMap(data.categoryCounts, number)
    const categorySelectedCounts = categoryMap(data.categorySelectedCounts, number)

    if (categorySelectedCounts) {
        for (const [key, count] of Object.entries(categorySelectedCounts)) {
            const total = categoryCounts?.[Number(key) as EntityCategory]

            if (count > selectedCount || (total !== undefined && count > total)) {
                return malformed()
            }
        }
    }

    if (selectedCount > candidateCount || (data.mode !== "all" && data.mode !== "none" && data.mode !== "custom")) {
        return malformed()
    }

    return {
        revision: checkNumber(data.revision),
        version: checkNumber(data.version),
        candidateCount,
        selectedCount,
        mode: data.mode,
        segmentCount: checkNumber(data.segmentCount),
        ...(categorySelections !== undefined ? { categorySelections } : {}),
        ...(categoryCounts !== undefined ? { categoryCounts } : {}),
        ...(categorySelectedCounts !== undefined ? { categorySelectedCounts } : {}),
    }
}

export function parseMetadata(value: unknown): BatchMetadata {
    const data = object(value)

    if (typeof data.fileName !== "string" || !data.fileName ||
        typeof data.hasExport !== "boolean" || typeof data.hasRestore !== "boolean" ||
        typeof data.canRestore !== "boolean" || !number(data.restoreCount) ||
        typeof data.supportsPagedReview !== "boolean") {
        return malformed()
    }

    const review = data.review === null ? null : parseReview(data.review)
    const added = data.residualReviewAddedCount
    const truncated = data.residualIssuesTruncated
    const start = data.residualReviewStartId

    if ((added !== undefined && (!number(added) || (review !== null && added > review.candidateCount))) ||
        (truncated !== undefined && typeof truncated !== "boolean") ||
        (start !== undefined && start !== null && (!number(start) || !number(added) || added === 0 ||
            !Number.isSafeInteger(start + added) || (review !== null && start + added > review.candidateCount)))) {
        return malformed()
    }

    return {
        summary: parseSummary(data.summary),
        fileName: data.fileName,
        hasExport: data.hasExport,
        hasRestore: data.hasRestore,
        canRestore: data.canRestore,
        restoreCount: data.restoreCount,
        supportsPagedReview: data.supportsPagedReview,
        review,
        ...(typeof added === "number" ? { residualReviewAddedCount: added } : {}),
        ...(typeof truncated === "boolean" ? { residualIssuesTruncated: truncated } : {}),
        ...(start === null || typeof start === "number" ? { residualReviewStartId: start } : {}),
    }
}

export function parseReviewItem(value: unknown): ReviewItem {
    const data = object(value)

    if (!number(data.id) || !number(data.segmentIndex) || !number(data.start) ||
        !number(data.length) || data.length === 0 || !Number.isSafeInteger(data.start + data.length) ||
        !isCategory(data.category) || typeof data.selected !== "boolean" ||
        typeof data.overlapsSelected !== "boolean" ||
        typeof data.preview !== "string" || data.preview.length > reviewTextLength ||
        !number(data.previewStart) || data.previewStart > data.start) {
        return malformed()
    }

    return {
        id: data.id,
        segmentIndex: data.segmentIndex,
        start: data.start,
        length: data.length,
        category: data.category,
        selected: data.selected,
        overlapsSelected: data.overlapsSelected,
        preview: data.preview,
        previewStart: data.previewStart,
    }
}

export function parseReviewPage(value: unknown): ReviewPage {
    const data = object(value)

    if (!Array.isArray(data.items) || data.items.length > reviewPageSize) {
        return malformed()
    }

    const items = data.items.map(parseReviewItem)

    if (new Set(items.map(item => item.id)).size !== items.length) {
        return malformed()
    }

    return {
        items,
        nextCursor: nullableCursor(data.nextCursor),
        totalCount: checkNumber(data.totalCount),
        review: parseReview(data.review),
    }
}

function parseSegmentPage(value: unknown): SegmentPage {
    const data = object(value)

    if (!Array.isArray(data.items) || data.items.length > reviewPageSize) {
        return malformed()
    }

    const items = data.items.map(value => {
        const segment = object(value)
        return { index: checkNumber(segment.index), length: checkNumber(segment.length) }
    })

    if (new Set(items.map(item => item.index)).size !== items.length) {
        return malformed()
    }

    return {
        items,
        nextCursor: nullableCursor(data.nextCursor),
        totalCount: checkNumber(data.totalCount),
        review: parseReview(data.review),
    }
}

export function parseReviewText(value: unknown): ReviewText {
    const data = object(value)

    if (!number(data.index) || !number(data.start) || !number(data.totalLength) ||
        typeof data.text !== "string" || data.text.length > reviewTextLength + 2 ||
        data.start + data.text.length > data.totalLength) {
        return malformed()
    }

    return { index: data.index, start: data.start, text: data.text, totalLength: data.totalLength }
}

async function parsed<T>(response: Response, parse: (value: unknown) => T): Promise<T> {
    return parse(await apiTransport.json(response))
}

function sameUpload(value: UploadSession, id: string): UploadSession {
    if (value.id !== id) {
        return malformed()
    }

    return value
}

function sameJob(value: WorkflowSummary, id: string): WorkflowSummary {
    if (value.id !== id) {
        return malformed()
    }

    return value
}

export const batchApi = {
    async limits(signal?: AbortSignal): Promise<UploadLimits> {
        const response = await apiTransport.send(uploads + "/limits", "GET", undefined, undefined, signal)

        return await parsed(response, value => {
            const data = object(value)
            const maxParallelUploads = checkNumber(data.maxParallelUploads)
            const maxStorageBytes = checkNumber(data.maxStorageBytes)
            const limit = checkNumber(data.maxUploadBytes)

            if (!maxParallelUploads || maxParallelUploads > 4 || !limit || limit > maxUploadBytes || maxStorageBytes < limit) {
                return malformed()
            }

            return { maxParallelUploads, maxStorageBytes, maxUploadBytes: limit }
        })
    },

    async uploads(signal?: AbortSignal): Promise<UploadSession[]> {
        const response = await apiTransport.send(uploads, "GET", undefined, undefined, signal)

        return await parsed(response, value => {
            if (!Array.isArray(value)) {
                return malformed()
            }

            return value.map(parseUploadStatus)
        })
    },

    async begin(input: BeginUpload, signal?: AbortSignal): Promise<UploadSession> {
        if (input.kind === "restore" && (input.jobId === undefined || input.version === undefined)) {
            return invalidArgument("Укажите задание для восстановления.")
        }

        const response = await apiTransport.mutate(uploads, "POST", {
            fileName: input.fileName,
            totalBytes: argumentNumber(input.totalBytes),
            kind: input.kind,
            analyzeCategories: input.analyzeCategories,
            hideCategories: input.hideCategories,
            jobId: input.jobId === undefined ? null : pathId(input.jobId),
            version: input.version === undefined ? null : argumentNumber(input.version),
        }, signal)

        const started = await parsed(response, parseUploadStatus)

        if (started.kind !== input.kind || started.fileName !== input.fileName || started.totalBytes !== input.totalBytes ||
            (started.jobId ?? null) !== (input.jobId ?? null)) {
            return malformed()
        }

        return started
    },

    async status(id: string, signal?: AbortSignal): Promise<UploadSession> {
        const response = await apiTransport.send(uploadPath(id), "GET", undefined, undefined, signal)

        return sameUpload(await parsed(response, parseUploadStatus), id)
    },

    async sendChunk(id: string, offset: number, blob: Blob, hash: string, signal?: AbortSignal): Promise<UploadSession> {
        if (!/^[0-9a-f]{64}$/.test(hash) || blob.size <= 0 || blob.size > maxChunkBytes) {
            return invalidArgument("Некорректная часть файла.")
        }

        const response = await apiTransport.mutate(
            uploadPath(id) + "/chunks/" + argumentNumber(offset),
            "PUT",
            blob,
            signal,
            { "X-Chunk-SHA256": hash },
        )

        return sameUpload(await parsed(response, parseUploadStatus), id)
    },

    async complete(id: string, signal?: AbortSignal): Promise<WorkflowSummary> {
        const response = await apiTransport.mutate(uploadPath(id) + "/complete", "POST", undefined, signal)

        return await parsed(response, parseSummary)
    },

    async abortUpload(id: string): Promise<void> {
        const response = await apiTransport.mutate(uploadPath(id), "DELETE")

        if (response.status !== 204) {
            return malformed()
        }
    },

    async metadata(id: string, signal?: AbortSignal): Promise<BatchMetadata> {
        const response = await apiTransport.send(jobPath(id) + "/metadata", "GET", undefined, undefined, signal)
        const metadata = await parsed(response, parseMetadata)

        sameJob(metadata.summary, id)
        return metadata
    },

    async findings(id: string, filter: ReviewFilter, signal?: AbortSignal): Promise<ReviewPage> {
        const response = await apiTransport.send(jobPath(id) + "/review/findings" + query({
            revision: argumentNumber(filter.revision),
            cursor: filter.cursor,
            limit: reviewPageSize,
            filter: filter.filter,
            segmentIndex: filter.segmentIndex,
            category: filter.category,
        }), "GET", undefined, undefined, signal)

        return await parsed(response, parseReviewPage)
    },

    async segments(id: string, revision: number, cursor?: number | null, signal?: AbortSignal): Promise<SegmentPage> {
        const response = await apiTransport.send(jobPath(id) + "/review/segments" + query({
            revision: argumentNumber(revision),
            cursor,
            limit: reviewPageSize,
        }), "GET", undefined, undefined, signal)

        return await parsed(response, parseSegmentPage)
    },

    async text(id: string, segmentIndex: number, start: number, revision: number, signal?: AbortSignal): Promise<ReviewText> {
        const response = await apiTransport.send(
            jobPath(id) + "/review/segments/" + argumentNumber(segmentIndex) + query({
                start: argumentNumber(start),
                length: reviewTextLength,
                revision: argumentNumber(revision),
            }), "GET", undefined, undefined, signal,
        )
        const value = await parsed(response, parseReviewText)

        if (value.index !== segmentIndex) {
            return malformed()
        }

        return value
    },

    async select(id: string, review: ReviewState, command: SelectionCommand, requestId = crypto.randomUUID()): Promise<ReviewState> {
        const mode = "mode" in command ? command.mode : null
        const changes = "changes" in command ? command.changes : null
        const category = "category" in command ? command.category : null
        const categorySelected = "categorySelected" in command ? command.categorySelected : null

        if (category !== null && (!isCategory(category) || typeof categorySelected !== "boolean")) {
            return invalidArgument("Некорректная категория.")
        }

        if (changes && (changes.length === 0 || changes.length > 1000 ||
            changes.some(change => !number(change.id) || typeof change.selected !== "boolean"))) {
            return invalidArgument("Некорректный набор изменений.")
        }

        const response = await apiTransport.mutate(jobPath(id) + "/review/selection", "POST", {
            requestId: pathId(requestId),
            revision: argumentNumber(review.revision),
            version: argumentNumber(review.version),
            mode,
            changes,
            category,
            categorySelected,
        })

        return await parsed(response, parseReview)
    },

    async manual(
        id: string,
        review: ReviewState,
        range: { segmentIndex: number; start: number; length: number; category: EntityCategory },
        requestId = crypto.randomUUID(),
    ): Promise<{ review: ReviewState; item: ReviewItem }> {
        if (!number(range.segmentIndex) || !number(range.start) || !number(range.length) || !range.length ||
            !isCategory(range.category)) {
            return invalidArgument("Некорректный диапазон.")
        }

        const response = await apiTransport.mutate(jobPath(id) + "/review/manual", "POST", {
            requestId: pathId(requestId),
            revision: argumentNumber(review.revision),
            version: argumentNumber(review.version),
            ...range,
        })

        return await parsed(response, value => {
            const data = object(value)
            return { review: parseReview(data.review), item: parseReviewItem(data.item) }
        })
    },

    async export(id: string, jobVersion: number, review: ReviewState): Promise<WorkflowSummary> {
        const response = await apiTransport.mutate(jobPath(id) + "/review/export", "POST", {
            version: argumentNumber(jobVersion),
            reviewRevision: argumentNumber(review.revision),
            selectionVersion: argumentNumber(review.version),
        })

        return sameJob(await parsed(response, parseSummary), id)
    },

    downloadHref(id: string, kind: "export" | "restored"): string {
        if (kind !== "export" && kind !== "restored") {
            return invalidArgument("Некорректный тип результата.")
        }

        return jobPath(id) + "/artifacts/" + kind
    },
}

/** В манифесте уже есть дайджесты именно того снимка статуса, который проверяется. */
export const chunkTransport: ChunkTransport = {
    status: batchApi.status,
    manifest: async session => session.chunks ?? malformed(),
    sendChunk: batchApi.sendChunk,
    complete: batchApi.complete,
}
