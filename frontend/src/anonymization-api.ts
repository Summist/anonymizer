import type { AnalysisOptions } from "./upload-stream.ts"
import {
    ApiProblem,
    apiTransport,
} from "./identity-api.ts"
import {
    guidPattern,
    parseDetail,
    parseSummaries,
    parseSummary,
    validateDocument,
    type WorkflowDetail,
    type WorkflowSelection,
    type WorkflowSummary,
} from "./anonymization-model.ts"

const base = "/api/anonymization/jobs"

function path(id: string): string {
    if (!guidPattern.test(id)) {
        throw new ApiProblem(0, "Некорректный идентификатор задания.", "client.invalid_identifier")
    }

    return base + "/" + id
}

function checkVersion(version: number): void {
    if (!Number.isSafeInteger(version) || version < 0) {
        throw new ApiProblem(0, "Обновите состояние задания и попробуйте ещё раз.", "client.invalid_version")
    }
}

function fileBody(file: File, version?: number, options?: AnalysisOptions): FormData {
    const issue = validateDocument(file)

    if (issue) {
        throw new ApiProblem(0, issue, "client.invalid_document")
    }

    const form = new FormData()
    form.append("file", file)

    if (options) {
        form.append("analyzeCategories", JSON.stringify(options.analyzeCategories))
        form.append("hideCategories", JSON.stringify(options.hideCategories))
    }

    if (version !== undefined) {
        checkVersion(version)
        form.append("version", String(version))
    }

    return form
}

async function summary(response: Response, expectedId?: string): Promise<WorkflowSummary> {
    const value = parseSummary(await apiTransport.json(response))

    if (expectedId !== undefined && value.id !== expectedId) {
        throw new ApiProblem(response.status, "Сервер вернул неожиданное задание.", "client.invalid_response")
    }

    return value
}

function safeDownloadName(header: string | null): string {
    if (header) {
        let value: string | undefined
        const unicode = /filename\*=UTF-8''([^;]+)/i.exec(header)
        const plain = /filename="([^"]*)"|filename=([^;]+)/i.exec(header)

        if (unicode) {
            try {
                value = decodeURIComponent(unicode[1])
            } catch {
                // Неверный заголовок не должен задавать имя локального файла.
            }
        }

        value ??= plain?.[1] ?? plain?.[2]
        value = value?.trim().replace(/[\\/:*?"<>|\p{Cc}]/gu, "_").replace(/^[.\s]+|[.\s]+$/g, "")

        if (value) {
            return value.slice(0, 180)
        }
    }

    return "anonymizer-result"
}

export const anonymizationApi = {
    csrfToken: apiTransport.csrfToken,

    async list(signal?: AbortSignal): Promise<WorkflowSummary[]> {
        const response = await apiTransport.send(base, "GET", undefined, undefined, signal)
        return parseSummaries(await apiTransport.json(response))
    },

    async get(id: string, signal?: AbortSignal): Promise<WorkflowDetail> {
        const response = await apiTransport.send(path(id), "GET", undefined, undefined, signal)
        const detail = parseDetail(await apiTransport.json(response))

        if (detail.summary.id !== id) {
            throw new ApiProblem(response.status, "Сервер вернул неожиданное задание.", "client.invalid_response")
        }

        return detail
    },

    async create(file: File, options?: AnalysisOptions): Promise<WorkflowSummary> {
        const response = await apiTransport.mutate(base, "POST", fileBody(file, undefined, options))
        return await summary(response)
    },

    async export(id: string, version: number, selections: WorkflowSelection[]): Promise<WorkflowSummary> {
        checkVersion(version)

        const response = await apiTransport.mutate(path(id) + "/export", "POST", { version, selections })
        return await summary(response, id)
    },

    async restore(id: string, version: number, file: File): Promise<WorkflowSummary> {
        const response = await apiTransport.mutate(path(id) + "/restore", "POST", fileBody(file, version))
        return await summary(response, id)
    },

    async cancel(id: string, version: number): Promise<WorkflowSummary> {
        checkVersion(version)

        const response = await apiTransport.mutate(path(id) + "/cancel", "POST", { version })
        return await summary(response, id)
    },

    async remove(id: string): Promise<void> {
        const response = await apiTransport.mutate(path(id), "DELETE")

        if (response.status !== 204) {
            throw new ApiProblem(response.status, "Сервер не подтвердил удаление.", "client.invalid_response")
        }
    },

    async download(id: string, kind: "export" | "restored"): Promise<{ blob: Blob; fileName: string }> {
        if (kind !== "export" && kind !== "restored") {
            throw new ApiProblem(0, "Некорректный тип результата.", "client.invalid_result")
        }

        const response = await apiTransport.send(path(id) + "/download/" + kind, "GET")

        if (!response.headers.get("Content-Disposition")?.toLowerCase().startsWith("attachment")) {
            throw new ApiProblem(response.status, "Сервер не вернул файл для скачивания.", "client.invalid_response")
        }

        return {
            blob: await response.blob(),
            fileName: safeDownloadName(response.headers.get("Content-Disposition")),
        }
    },
}
