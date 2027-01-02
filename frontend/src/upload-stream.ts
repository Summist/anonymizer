import type { EntityCategory, WorkflowSummary } from "./anonymization-model.ts"

export const maxUploadBytes = 1024 * 1024 * 1024
export const maxChunkBytes = 16 * 1024 * 1024
export const minChunkBytes = 1024 * 1024
export const streamingExtensions = ".txt,.md,.csv,.xlsx"

export function isLegacyDocument(file: Pick<File, "name">): boolean {
    return /\.docx$/i.test(file.name)
}

export type AnalysisOptions = {
    analyzeCategories: EntityCategory[]
    hideCategories: EntityCategory[]
}

export type UploadLimits = {
    maxParallelUploads: number
    maxUploadBytes: number
    maxStorageBytes: number
}

/** Каждый исполнитель обрабатывает один файл целиком, не опережая подтверждения блоков. */
export async function runUploadQueue<T, R>(
    files: readonly T[],
    limit: number,
    signal: AbortSignal,
    transfer: (file: T, index: number) => Promise<R>,
): Promise<PromiseSettledResult<R>[]> {
    if (!Number.isSafeInteger(limit) || limit < 1) {
        throw new RangeError("Некорректное число параллельных загрузок.")
    }

    let next = 0
    const results: PromiseSettledResult<R>[] = []

    async function worker() {
        while (!signal.aborted && next < files.length) {
            const index = next++

            try {
                const value = await transfer(files[index], index)
                results[index] = { status: "fulfilled", value }
            } catch (reason) {
                // Ошибка одного файла не должна прерывать остальные передачи.
                results[index] = { status: "rejected", reason }
            }
        }
    }

    await Promise.all(Array.from({ length: Math.min(files.length, limit) }, worker))
    return results
}

export type UploadKind = "analysis" | "restore"

export type UploadChunk = {
    offset: number
    length: number
    sha256: string
}

/** Представление для клиента вне зависимости от имён полей HTTP DTO. */
export type UploadSession = {
    id: string
    kind: UploadKind
    fileName: string
    totalBytes: number
    chunkSize: number
    nextOffset: number
    chunks?: UploadChunk[]
    expiresAt?: string
    jobId?: string | null
    completed?: boolean
    job?: WorkflowSummary | null
}

export type UploadProgress = {
    phase: "checking" | "uploading" | "completing"
    confirmedBytes: number
    verifiedBytes: number
    totalBytes: number
}

export type ChunkTransport = {
    status(id: string, signal?: AbortSignal): Promise<UploadSession>
    manifest(session: UploadSession, signal?: AbortSignal): Promise<UploadChunk[]>
    sendChunk(id: string, offset: number, blob: Blob, hash: string, signal?: AbortSignal): Promise<UploadSession>
    complete(id: string, signal?: AbortSignal): Promise<WorkflowSummary>
}

export function validateStreamingDocument(
    file: Pick<File, "name" | "size">,
    uploadLimit = maxUploadBytes,
): string | null {
    if (file.name.length > 160 || /[\\\/:\p{Cc}]/u.test(file.name)) {
        return "Выберите файл с допустимым именем длиной до 160 символов."
    }

    if (isLegacyDocument(file)) {
        return "DOCX пока обрабатывается в обычном режиме до 4 МиБ."
    }

    if (!/\.(txt|md|csv|xlsx)$/i.test(file.name)) {
        return "Выберите файл TXT, MD, CSV или XLSX."
    }

    if (!Number.isSafeInteger(file.size) || file.size <= 0 || file.size > maxUploadBytes) {
        return "Файл должен быть непустым и не больше 1 ГиБ."
    }

    if (file.size > uploadLimit) {
        return "Файл превышает доступный лимит загрузки."
    }

    return null
}

/** Хэшируется только отдельный ограниченный срез, а не весь файл. */
export async function chunkHash(blob: Blob): Promise<string> {
    if (blob.size <= 0 || blob.size > maxChunkBytes) {
        throw new Error("Недопустимый размер части файла.")
    }

    const buffer = await blob.arrayBuffer()
    const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", buffer))
    return Array.from(digest, byte => byte.toString(16).padStart(2, "0")).join("")
}

function checkSession(session: UploadSession, expected: UploadSession, file: File) {
    if (session.id !== expected.id || session.kind !== expected.kind ||
        session.fileName !== file.name || session.totalBytes !== file.size ||
        (session.jobId ?? null) !== (expected.jobId ?? null) ||
        session.chunkSize !== expected.chunkSize ||
        !Number.isSafeInteger(session.chunkSize) ||
        session.chunkSize < minChunkBytes || session.chunkSize > maxChunkBytes ||
        !Number.isSafeInteger(session.nextOffset) || session.nextOffset < 0 ||
        session.nextOffset > session.totalBytes ||
        (session.nextOffset !== session.totalBytes && session.nextOffset % session.chunkSize !== 0)) {
        throw new Error("Сеанс загрузки не соответствует выбранному файлу.")
    }
}

async function verifyPrefix(
    file: File,
    session: UploadSession,
    manifest: UploadChunk[],
    onVerified: (bytes: number) => void,
    signal?: AbortSignal,
): Promise<void> {
    if (manifest.length > Math.ceil(session.totalBytes / session.chunkSize)) {
        throw new Error("Некорректный список загруженных частей.")
    }

    let offset = 0

    for (const chunk of manifest) {
        signal?.throwIfAborted()

        const length = Math.min(session.chunkSize, session.totalBytes - offset)

        if (chunk.offset !== offset || chunk.length !== length ||
            chunk.length <= 0 || chunk.offset + chunk.length > session.nextOffset ||
            !/^[0-9a-f]{64}$/.test(chunk.sha256)) {
            throw new Error("Некорректный список загруженных частей.")
        }

        const actual = await chunkHash(file.slice(offset, offset + chunk.length))
        signal?.throwIfAborted()

        if (actual !== chunk.sha256) {
            throw new Error("Выбранный файл не совпадает с ранее загруженными частями. Пожалуйста, выберите тот же файл.")
        }

        offset += chunk.length
        onVerified(offset)
    }

    if (offset !== session.nextOffset) {
        throw new Error("Не удалось подтвердить ранее загруженные части файла.")
    }
}

/**
 * Передаёт только одну часть за раз. При потере ответа ничего не повторяет
 * автоматически: повторное возобновление сверит подтверждённый префикс.
 */
export async function uploadStream(
    file: File,
    session: UploadSession,
    transport: ChunkTransport,
    options: {
        signal?: AbortSignal
        onProgress?: (progress: UploadProgress) => void
    } = {},
): Promise<WorkflowSummary> {
    const { signal, onProgress } = options
    const issue = validateStreamingDocument(file)

    if (issue) {
        throw new Error(issue)
    }

    signal?.throwIfAborted()

    let current = await transport.status(session.id, signal)
    checkSession(current, session, file)
    signal?.throwIfAborted()

    if (current.completed && current.job) {
        if (current.kind === "restore" && current.jobId !== current.job.id) {
            throw new Error("Сервер подтвердил другое задание.")
        }

        return current.job
    }

    function report(phase: UploadProgress["phase"], verifiedBytes: number) {
        onProgress?.({
            phase,
            confirmedBytes: current.nextOffset,
            verifiedBytes,
            totalBytes: current.totalBytes,
        })
    }

    if (current.nextOffset > 0) {
        report("checking", 0)

        // Статус и список частей принадлежат одной версии сеанса.
        const chunks = await transport.manifest(current, signal)

        await verifyPrefix(
            file,
            current,
            chunks,
            bytes => report("checking", bytes),
            signal,
        )
    }

    report("uploading", current.nextOffset)

    while (current.nextOffset < current.totalBytes) {
        signal?.throwIfAborted()

        const offset = current.nextOffset
        const part = file.slice(offset, Math.min(offset + current.chunkSize, current.totalBytes))
        const hash = await chunkHash(part)
        signal?.throwIfAborted()

        const next = await transport.sendChunk(current.id, offset, part, hash, signal)
        checkSession(next, session, file)

        if (next.nextOffset !== offset + part.size) {
            throw new Error("Состояние загрузки изменилось. Возобновите её для сверки частей.")
        }

        current = next
        report("uploading", current.nextOffset)
    }

    signal?.throwIfAborted()
    report("completing", current.totalBytes)

    const result = await transport.complete(current.id, signal)

    if (current.kind === "restore" && result.id !== current.jobId) {
        throw new Error("Сервер подтвердил другое задание.")
    }

    return result
}
