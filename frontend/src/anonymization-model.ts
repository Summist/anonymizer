/** Состояния задания и категории, синхронизированные с контрактом Anonymization. */
export const Stage = {
    Queued: 1,
    Scanning: 2,
    Review: 3,
    ExportQueued: 4,
    Exporting: 5,
    Exported: 6,
    RestoreQueued: 7,
    Restoring: 8,
    Restored: 9,
    Failed: 10,
    Cancelled: 11,
    NeedsReview: 12,
} as const

export type WorkflowStage = typeof Stage[keyof typeof Stage]

export const categoryLabels = {
    1: "Телефон",
    2: "Электронная почта",
    3: "ИНН",
    4: "СНИЛС",
    5: "ОГРН",
    6: "ОГРНИП",
    7: "Паспорт",
    8: "Банковский счёт",
    9: "БИК",
    10: "Банковская карта",
    11: "Дата рождения",
    12: "IP-адрес",
    13: "Номер документа",
    14: "Транспорт",
    15: "Реквизиты организации",
    16: "Дата",
    17: "Секрет",
    18: "Облачная ссылка",
    19: "Кадастровый номер",
    20: "Логин",
    21: "ФИО",
    22: "Организация",
    23: "Адрес",
} as const

export type EntityCategory = keyof typeof categoryLabels

export const stageLabels: Record<WorkflowStage, string> = {
    [Stage.Queued]: "Ожидает анализа",
    [Stage.Scanning]: "Анализ",
    [Stage.Review]: "Проверка находок",
    [Stage.ExportQueued]: "Ожидает обезличивания",
    [Stage.Exporting]: "Обезличивание",
    [Stage.Exported]: "Копия готова",
    [Stage.RestoreQueued]: "Ожидает восстановления",
    [Stage.Restoring]: "Восстановление",
    [Stage.Restored]: "Восстановлено",
    [Stage.Failed]: "Ошибка",
    [Stage.Cancelled]: "Отменено",
    [Stage.NeedsReview]: "Нужна повторная проверка",
}

const phaseLabels = {
    malware: "Антивирусная проверка",
    count: "Подсчитываем фрагменты",
    scan: "Поиск чувствительных данных",
    prepare: "Подготовка замены",
    write: "Запись документа",
    verify: "Проверка результата",
    restore: "Восстановление значений",
} as const

export type WorkflowMetrics = {
    phase: keyof typeof phaseLabels
    processed: number
    total: number | null
}

export type WorkflowProgress = {
    id: string
    stage: WorkflowStage
    progress: number
    version: number
    errorCode: string | null
    metrics?: WorkflowMetrics
}

export type WorkflowSummary = WorkflowProgress & {
    createdAt: string
    updatedAt: string
}

export type WorkflowSegment = {
    index: number
    text: string
}

export type WorkflowSelection = {
    segmentIndex: number
    start: number
    length: number
    category: EntityCategory
}

export type WorkflowDetail = {
    summary: WorkflowSummary
    fileName: string
    segments: WorkflowSegment[]
    findings: WorkflowSelection[]
    hasExport: boolean
    hasRestore: boolean
    selections?: WorkflowSelection[] | null
    canRestore?: boolean
    restoreCount?: number
}

export const fileLimit = 4 * 1024 * 1024
export const selectionLimit = 30_000
export const documentExtensions = ".txt,.md,.csv,.docx,.xlsx"
export const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

export function isActive(stage: WorkflowStage): boolean {
    return stage === Stage.Queued ||
        stage === Stage.Scanning ||
        stage === Stage.ExportQueued ||
        stage === Stage.Exporting ||
        stage === Stage.RestoreQueued ||
        stage === Stage.Restoring
}

export function canReview(stage: WorkflowStage): boolean {
    return stage === Stage.Review || stage === Stage.NeedsReview
}

export function validateDocument(file: File): string | null {
    if (file.name.length > 160 || /[\\\/:\p{Cc}]/u.test(file.name)) {
        return "Выберите файл с допустимым именем длиной до 160 символов."
    }

    if (!/\.(txt|md|csv|docx|xlsx)$/i.test(file.name)) {
        return "Выберите файл TXT, MD, CSV, DOCX или XLSX."
    }

    if (file.size === 0 || file.size > fileLimit) {
        return "Файл должен быть непустым и не больше 4 МиБ."
    }

    return null
}

function object(value: unknown): Record<string, unknown> {
    if (typeof value !== "object" || value === null || Array.isArray(value)) {
        throw new TypeError("Некорректный ответ Anonymization.")
    }

    return value as Record<string, unknown>
}

function invalidResponse(): never {
    throw new TypeError("Некорректный ответ Anonymization.")
}

function nonNegativeInteger(value: unknown): value is number {
    return typeof value === "number" && Number.isSafeInteger(value) && value >= 0
}

export function isCategory(value: unknown): value is EntityCategory {
    return typeof value === "number" && Number.isInteger(value) && Object.hasOwn(categoryLabels, value)
}

export function parseProgress(value: unknown): WorkflowProgress {
    const data = object(value)

    if (typeof data.id !== "string" || !guidPattern.test(data.id) ||
        typeof data.stage !== "number" || !Number.isInteger(data.stage) || !Object.hasOwn(stageLabels, data.stage) ||
        !nonNegativeInteger(data.version) || !nonNegativeInteger(data.progress) || data.progress > 100 ||
        !(data.errorCode === null || (typeof data.errorCode === "string" && /^[a-z0-9_.-]{1,100}$/i.test(data.errorCode)))) {
        return invalidResponse()
    }

    const stage = data.stage as WorkflowStage
    let metrics: WorkflowMetrics | undefined

    if (data.metrics !== null && data.metrics !== undefined) {
        const candidate = object(data.metrics)

        if (typeof candidate.phase !== "string" || !Object.hasOwn(phaseLabels, candidate.phase) ||
            !nonNegativeInteger(candidate.processed) ||
            !(candidate.total === null || (nonNegativeInteger(candidate.total) && candidate.total >= candidate.processed))) {
            return invalidResponse()
        }

        if (isActive(stage)) {
            metrics = { phase: candidate.phase as WorkflowMetrics["phase"], processed: candidate.processed, total: candidate.total }
        }
    }

    return {
        id: data.id,
        stage,
        progress: data.progress,
        version: data.version,
        errorCode: data.errorCode,
        ...(metrics ? { metrics } : {}),
    }
}

export function parseSummary(value: unknown): WorkflowSummary {
    const data = object(value)
    const progress = parseProgress(data)

    if (typeof data.createdAt !== "string" || !Number.isFinite(Date.parse(data.createdAt)) ||
        typeof data.updatedAt !== "string" || !Number.isFinite(Date.parse(data.updatedAt))) {
        return invalidResponse()
    }

    return { ...progress, createdAt: data.createdAt, updatedAt: data.updatedAt }
}

export function parseSummaries(value: unknown): WorkflowSummary[] {
    if (!Array.isArray(value)) {
        return invalidResponse()
    }

    const result = value.map(parseSummary)
    if (new Set(result.map(item => item.id)).size !== result.length) {
        return invalidResponse()
    }

    return result
}

export function parseDetail(value: unknown): WorkflowDetail {
    const data = object(value)

    if (typeof data.fileName !== "string" || data.fileName.length === 0 ||
        !Array.isArray(data.segments) || !Array.isArray(data.findings) ||
        typeof data.hasExport !== "boolean" || typeof data.hasRestore !== "boolean") {
        return invalidResponse()
    }

    const segments = data.segments.map(value => {
        const segment = object(value)

        if (!nonNegativeInteger(segment.index) || typeof segment.text !== "string") {
            return invalidResponse()
        }

        return { index: segment.index, text: segment.text }
    })

    const byIndex = new Map(segments.map(segment => [segment.index, segment]))
    if (byIndex.size !== segments.length) {
        return invalidResponse()
    }

    function readSelection(value: unknown): WorkflowSelection {
        const finding = object(value)

        if (!nonNegativeInteger(finding.segmentIndex) || !nonNegativeInteger(finding.start) ||
            !nonNegativeInteger(finding.length) || !isCategory(finding.category)) {
            return invalidResponse()
        }

        const selection = {
            segmentIndex: finding.segmentIndex,
            start: finding.start,
            length: finding.length,
            category: finding.category,
        }

        const segment = byIndex.get(selection.segmentIndex)
        if (!segment || !validSelection(selection, segment)) {
            return invalidResponse()
        }

        return selection
    }

    const findings = data.findings.map(readSelection)
    let selections: WorkflowSelection[] | null | undefined

    if (data.selections === null) {
        selections = null
    } else if (data.selections !== undefined) {
        if (!Array.isArray(data.selections)) {
            return invalidResponse()
        }

        selections = data.selections.map(readSelection)
        if (defaultSelections(selections).length !== selections.length) {
            return invalidResponse()
        }
    }

    if ((data.canRestore !== undefined && typeof data.canRestore !== "boolean") ||
        (data.restoreCount !== undefined && (!nonNegativeInteger(data.restoreCount) || data.restoreCount > 3))) {
        return invalidResponse()
    }

    return {
        summary: parseSummary(data.summary),
        fileName: data.fileName,
        segments,
        findings,
        hasExport: data.hasExport,
        hasRestore: data.hasRestore,
        ...(selections !== undefined ? { selections } : {}),
        ...(typeof data.canRestore === "boolean" ? { canRestore: data.canRestore } : {}),
        ...(typeof data.restoreCount === "number" ? { restoreCount: data.restoreCount } : {}),
    }
}

/** Проверяет диапазон в точных UTF-16 координатах, не расщепляя суррогатную пару. */
export function validSelection(selection: WorkflowSelection, segment: WorkflowSegment): boolean {
    const end = selection.start + selection.length

    return selection.segmentIndex === segment.index &&
        nonNegativeInteger(selection.start) &&
        nonNegativeInteger(selection.length) && selection.length > 0 &&
        Number.isSafeInteger(end) && end <= segment.text.length &&
        isCategory(selection.category) &&
        isBoundary(segment.text, selection.start) &&
        isBoundary(segment.text, end)
}

function isBoundary(text: string, index: number): boolean {
    if (index <= 0 || index >= text.length) {
        return true
    }

    const before = text.charCodeAt(index - 1)
    const after = text.charCodeAt(index)

    return !(before >= 0xd800 && before <= 0xdbff && after >= 0xdc00 && after <= 0xdfff)
}

export function selectionKey(selection: WorkflowSelection): string {
    return [selection.segmentIndex, selection.start, selection.length, selection.category].join(":")
}

export function intersects(a: WorkflowSelection, b: WorkflowSelection): boolean {
    return a.segmentIndex === b.segmentIndex &&
        a.start < b.start + b.length && b.start < a.start + a.length
}

/** Предлагает непересекающийся набор, предпочитая более длинную находку при одинаковом начале. */
export function defaultSelections(findings: readonly WorkflowSelection[]): WorkflowSelection[] {
    const ordered = [...findings].sort((a, b) =>
        a.segmentIndex - b.segmentIndex || a.start - b.start || b.length - a.length || a.category - b.category)

    const result: WorkflowSelection[] = []
    for (const finding of ordered) {
        const previous = result.at(-1)

        if (!previous || !intersects(previous, finding)) {
            result.push(finding)
        }
    }

    return result
}

/** Альтернативная находка снимает выбор с пересекающихся диапазонов. */
export function toggleSelection(
    selected: readonly WorkflowSelection[],
    finding: WorkflowSelection,
    checked: boolean,
): WorkflowSelection[] {
    if (checked) {
        return [...selected.filter(item => !intersects(item, finding)), finding]
    }

    return selected.filter(item => selectionKey(item) !== selectionKey(finding))
}

/** Поздний пакет не откатывает состояние; HTTP не стирает телеметрию той же версии. */
export function mergeProgress(summary: WorkflowSummary, update: WorkflowProgress): WorkflowSummary {
    if (summary.id !== update.id || summary.version > update.version) {
        return summary
    }

    const sameVersion = summary.version === update.version
    const sameStage = summary.stage === update.stage

    if (sameVersion && (!sameStage || summary.progress !== update.progress)) {
        return summary
    }

    const { metrics: oldMetrics, ...previous } = summary
    const { metrics: newMetrics, ...current } = update
    let metrics = newMetrics

    if (sameVersion && sameStage && oldMetrics) {
        if (!newMetrics || (oldMetrics.phase === newMetrics.phase && oldMetrics.processed > newMetrics.processed)) {
            metrics = oldMetrics
        }
    }

    if (!isActive(update.stage)) {
        metrics = undefined
    }

    return { ...previous, ...current, ...(metrics ? { metrics } : {}) }
}

/**
 * Процент приходит только от сервера. Неизвестный объём работы и AV-проверка
 * остаются неопределёнными: завершение передачи байтов не означает окончание проверки.
 */
export function progressPresentation(progress: WorkflowProgress) {
    const queued = progress.stage === Stage.Queued || progress.stage === Stage.ExportQueued || progress.stage === Stage.RestoreQueued
    const metrics = queued ? undefined : progress.metrics
    const initialMalware = !metrics && progress.progress < 10 && (progress.stage === Stage.Scanning || progress.stage === Stage.Restoring)
    const label = queued ? stageLabels[progress.stage] : metrics ? phaseLabels[metrics.phase]
        : initialMalware ? phaseLabels.malware : stageLabels[progress.stage]
    const counting = metrics?.phase === "count"
    const determinate = Boolean(!queued && metrics && !counting && metrics.phase !== "malware" && metrics.total !== null && metrics.total > 0)

    return {
        label,
        queued,
        determinate,
        percentage: queued || counting || progress.progress === 0 ? null : progress.progress,
        metrics,
    }
}

/**
 * Браузер нормализует CRLF в textarea до LF. Сохраняем отображаемую строку
 * и соответствие границ, чтобы ручное выделение относилось к исходной строке.
 */
export function textPreview(source: string) {
    const collapsed: number[] = []
    const originalSecond: number[] = []
    const pairs = /\r\n/g

    for (const match of source.matchAll(pairs)) {
        const index = match.index
        collapsed.push(index - collapsed.length)
        originalSecond.push(index + 1)
    }

    function countBefore(values: number[], index: number): number {
        let start = 0
        let end = values.length

        while (start < end) {
            const middle = Math.floor((start + end) / 2)

            if (values[middle] < index) {
                start = middle + 1
            } else {
                end = middle
            }
        }

        return start
    }

    return {
        text: source.replace(/\r\n?/g, "\n"),
        toOriginal: (index: number) => index + countBefore(collapsed, index),
        toDisplay: (index: number) => index - countBefore(originalSecond, index),
    }
}

/** Понятные объяснения стабильных кодов без вывода серверного detail или исходного документа. */
const workflowErrors: Readonly<Record<string, string>> = {
    "anonymization.invalid_file_name": "Имя файла не прошло проверку. Переименуйте файл и попробуйте снова.",
    "anonymization.invalid_file_size": "Выберите непустой файл размером до 4 МиБ.",
    "anonymization.unsupported_format": "Поддерживаются TXT, MD, CSV, DOCX и XLSX.",
    "anonymization.invalid_document": "Документ не прошёл проверку формата или содержит неподдерживаемые элементы.",
    "anonymization.invalid_document_replacement": "Не удалось безопасно изменить документ. Проверьте диапазоны.",
    "anonymization.invalid_selection": "Некорректный диапазон или слишком много находок. Проверьте выбор.",
    "anonymization.residual_candidates": "Защитная проверка обнаружила возможные необезличенные данные. Новый файл не опубликован.",
    "anonymization.residual_review_required": "После замены обнаружены дополнительные находки. Проверьте их перед формированием новой копии.",
    "anonymization.residual_limit": "Защитная проверка не смогла безопасно завершить обезличивание в допустимых пределах. Файл не опубликован.",
    "anonymization.residual_selection_conflict": "Повторная проверка не смогла безопасно согласовать пересекающиеся диапазоны. Файл не опубликован.",
    "anonymization.review_required": "Задание должно находиться на этапе проверки находок. Обновите состояние и завершите выбор диапазонов.",
    "anonymization.overlapping_selection": "Выбранные диапазоны пересекаются. Оставьте только одну находку в каждом пересечении.",
    "anonymization.restore_revision_limit": "В этом задании уже сохранено максимальное число результатов восстановления (3).",
    "anonymization.export_required": "Для восстановления нужна обезличенная копия с маркерами этого задания.",
    "anonymization.invalid_marker": "Файл содержит неподходящий или изменённый маркер.",
    "anonymization.no_markers": "В загруженном файле не найдены маркеры для восстановления.",
    "anonymization.scanner_unavailable": "Проверка безопасности файлов временно недоступна. Обратитесь к администратору.",
    "anonymization.malware_detected": "Файл заблокирован проверкой безопасности.",
    "anonymization.text_too_large": "Документ содержит слишком много текста для анализа.",
    "anonymization.too_many_findings": "В документе слишком много находок. Разделите его на несколько файлов.",
    "anonymization.jobs_limit": "Достигнут лимит сохранённых заданий. Удалите ненужные завершённые задания.",
    "anonymization.pending_jobs_limit": "Слишком много заданий в обработке. Дождитесь завершения.",
    "anonymization.output_too_large": "Результат превышает допустимый размер.",
    "anonymization.processing_failed": "Не удалось безопасно обработать документ.",
    "anonymization.payload_too_large": "Исходный документ или результат превышает допустимый объём хранения.",
}

export function workflowErrorMessage(code: string | null | undefined): string | undefined {
    return code && Object.hasOwn(workflowErrors, code) ? workflowErrors[code] : undefined
}
