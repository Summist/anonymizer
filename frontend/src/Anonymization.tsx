import {
    useCallback,
    useEffect,
    useId,
    useMemo,
    useRef,
    useState,
    type FormEvent,
} from "react"
import { ApiProblem, type UserProfile } from "./identity-api"
import { anonymizationApi } from "./anonymization-api"
import { batchApi, residualReviewRange, type BatchMetadata, type ReviewState } from "./anonymization-batch-api"
import type { AnalysisOptions, UploadSession } from "./upload-stream"
import ChunkUpload from "./ChunkUpload"
import BatchReview from "./BatchReview"
import CategoryChoices, { AnalysisChoices, initialAnalysis } from "./CategoryChoices"
import { legacyCategoryChoices, selectLegacyCategory } from "./anonymization-category-review"
import { watchProgress, type ProgressConnection } from "./anonymization-progress"
import {
    Stage,
    categoryLabels,
    stageLabels,
    canReview,
    defaultSelections,
    documentExtensions,
    intersects,
    isActive,
    isCategory,
    mergeProgress,
    progressPresentation,
    selectionKey,
    selectionLimit,
    textPreview,
    toggleSelection,
    validSelection,
    validateDocument,
    workflowErrorMessage,
    type EntityCategory,
    type WorkflowDetail,
    type WorkflowProgress,
    type WorkflowSelection,
    type WorkflowSummary,
} from "./anonymization-model"

const symbols = {
    file: "M5 3h9l5 5v13H5zM14 3v6h6M8 13h8m-8 4h6",
    arrow: "M4 12h16m-6-6 6 6-6 6",
    back: "M20 12H4m6-6-6 6 6 6",
    download: "M12 3v12m-5-5 5 5 5-5M4 16v4h16v-4",
    refresh: "M20 5v6h-6M4 19v-6h6M20 11a8 8 0 0 0-13.5-5.8M4 13a8 8 0 0 0 13.5 5.8",
    trash: "M4 7h16M9 7V4h6v3m3 0-1 14H7L6 7m4 4v6m4-6v6",
    shield: "M12 3 4 6v6c0 5 8 9 8 9s8-4 8-9V6zM9 12l2 2 4-4",
    add: "M12 5v14M5 12h14",
    left: "m14 6-6 6 6 6",
    right: "m10 6 6 6-6 6",
    check: "m5 12 4 4 10-10",
}

function Icon({ name, size = 18 }: { name: keyof typeof symbols; size?: number }) {
    return <svg
        width={size}
        height={size}
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.7"
        strokeLinecap="round"
        strokeLinejoin="round"
        aria-hidden="true"
    ><path d={symbols[name]}/></svg>
}

type Confirmation = {
    title: string
    text: string
    button: string
    danger?: boolean
    action: () => void
}

function ConfirmDialog({ confirmation, close }: { confirmation: Confirmation; close: () => void }) {
    const ref = useRef<HTMLDialogElement>(null)
    const titleId = useId()

    useEffect(() => {
        ref.current?.showModal()
    }, [])

    return <dialog
        className="anon-dialog"
        ref={ref}
        aria-labelledby={titleId}
        onCancel={event => {
            event.preventDefault()
            close()
        }}
    >
        <h2 id={titleId}>{confirmation.title}</h2>
        <p>{confirmation.text}</p>
        <div className="anon-button-row">
            <button type="button" className="anon-outline" autoFocus onClick={close}>Назад</button>
            <button
                type="button"
                className={confirmation.danger ? "anon-danger-button" : "anon-primary"}
                onClick={() => {
                    close()
                    confirmation.action()
                }}
            >{confirmation.button}</button>
        </div>
    </dialog>
}

function UploadForm({
    kind,
    pending,
    onUpload,
}: {
    kind: "original" | "restore"
    pending: boolean
    onUpload: (file: File, options?: AnalysisOptions) => Promise<boolean>
}) {
    const inputId = useId()
    const issueId = useId()
    const [file, setFile] = useState<File | null>(null)
    const [issue, setIssue] = useState<string | null>(null)
    const input = useRef<HTMLInputElement>(null)
    const restore = kind === "restore"
    const [options, setOptions] = useState(initialAnalysis)
    const empty = !restore && !options.analyzeCategories.length

    async function submit(event: FormEvent<HTMLFormElement>) {
        event.preventDefault()

        if (!file || issue || pending || empty) {
            return
        }

        if (!await onUpload(file, restore ? undefined : options)) {
            return
        }

        setFile(null)

        if (input.current) {
            input.current.value = ""
        }
    }

    return <form className={"anon-upload " + (restore ? "restore-upload" : "")} onSubmit={submit}>
        <h3>{restore ? "Восстановить данные" : "Новый документ"}</h3>
        <p>{restore
            ? "Загрузите файл с маркерами из этого задания. Результат появится здесь после восстановления."
            : "TXT, MD, CSV, DOCX, XLSX. До 4 МиБ."}</p>
        {!restore && <AnalysisChoices value={options} disabled={pending} onChange={setOptions}/>}
        {empty && <p className="anon-field-error" role="alert">Выберите хотя бы одну категорию для поиска.</p>}
        <div className="anon-file-control">
            <input
                ref={input}
                className="anon-file-input"
                id={inputId}
                type="file"
                accept={documentExtensions}
                disabled={pending}
                aria-describedby={issue ? issueId : undefined}
                aria-invalid={Boolean(issue)}
                onChange={event => {
                    const value = event.currentTarget.files?.[0] ?? null
                    setFile(value)
                    setIssue(value ? validateDocument(value) : null)
                }}
            />
            <label className="anon-file-label" htmlFor={inputId}>
                <Icon name="file" size={20}/>
                <span>{file?.name ?? "Выберите файл"}</span>
                <span className="anon-file-action">Обзор</span>
            </label>
        </div>
        {issue && <p className="anon-field-error" id={issueId} role="alert">{issue}</p>}
        <button className="anon-primary" type="submit" disabled={pending || !file || Boolean(issue) || empty}>
            {restore ? "Начать восстановление" : "Начать анализ"}
            <Icon name="arrow"/>
        </button>
    </form>
}

function statusClass(summary: WorkflowSummary): string {
    if (summary.stage === Stage.Failed) {
        return "error"
    }

    if (summary.stage === Stage.Cancelled) {
        return "neutral"
    }

    if (summary.stage === Stage.NeedsReview || summary.stage === Stage.Review) {
        return "review"
    }

    if (summary.stage === Stage.Exported || summary.stage === Stage.Restored) {
        return "success"
    }

    return "processing"
}

function formatDate(value: string) {
    return new Intl.DateTimeFormat("ru-RU", {
        day: "numeric",
        month: "short",
        hour: "2-digit",
        minute: "2-digit",
    }).format(new Date(value))
}

function JobList({
    jobs,
    selected,
    pending,
    choose,
}: {
    jobs: WorkflowSummary[]
    selected: string | null
    pending: boolean
    choose: (id: string) => void
}) {
    return jobs.length ? <ul className="anon-job-list">
        {jobs.map(job => <li key={job.id}>
            <button
                className={"anon-job " + (selected === job.id ? "selected" : "")}
                type="button"
                aria-current={selected === job.id ? "true" : undefined}
                disabled={pending}
                onClick={() => choose(job.id)}
            >
                <span className="anon-job-icon"><Icon name="file" size={20}/></span>
                <span className="anon-job-label">
                    <strong>{formatDate(job.createdAt)}</strong>
                    <span className="anon-job-reference">№ {job.id.slice(0, 8)}</span>
                    <span className={"anon-job-stage " + statusClass(job)}>{stageLabels[job.stage]}</span>
                </span>
                {isActive(job.stage) ? <span className="anon-job-percent">{progressPresentation(job).percentage === null ? "…" : `${job.progress}%`}</span>
                    : <Icon name="right" size={16}/>}
            </button>
        </li>)}
    </ul> : <p className="anon-list-empty">Здесь будут ваши задания.</p>
}

const progressFormatter = new Intl.NumberFormat("ru-RU")

function formatProgressCount(value: number, bytes: boolean): string {
    return progressFormatter.format(value) + (bytes ? " Б" : "")
}

function ProgressView({ summary, connection }: { summary: WorkflowSummary; connection: ProgressConnection }) {
    const view = progressPresentation(summary)
    const metrics = view.metrics
    const bytes = metrics?.phase === "malware"
    const counting = metrics?.phase === "count"

    return <div className="anon-progress">
        <div className="anon-progress-label">
            {view.percentage !== null && <strong>{view.percentage}<span>%</span></strong>}
            <div>
                <span>{view.label}</span>
                <small>{view.queued ? "Задание ещё не началось" : view.determinate ? `Осталось ${100 - summary.progress}% операции по оценке сервера` :
                    counting ? "Определяем объём документа для точного прогресса анализа" :
                        view.percentage === null ? "Точный объём работы пока неизвестен" : "Последняя контрольная точка операции"}</small>
            </div>
        </div>
        {!view.queued && <div className="anon-progress-track">
            <progress value={view.determinate ? summary.progress : undefined} max={100} aria-label={view.label}/>
        </div>}
        {metrics && (metrics.processed > 0 || (metrics.total !== null && metrics.total > 0)) &&
            <p className="anon-progress-count">{bytes ? "Передано на проверку: " : counting ? "Подсчитано фрагментов: " : "Обработано фрагментов: "}
                <b>{formatProgressCount(metrics.processed, bytes)}{metrics.total !== null && ` из ${formatProgressCount(metrics.total, bytes)}`}</b>
            </p>}
        <div className="anon-progress-source" role="status">
            <span className={connection === "live" ? "live" : ""}/>
            {connection === "live" ? "Обновление в реальном времени"
                : connection === "connecting" ? "Подключаем уведомления. Состояние проверяется автоматически."
                    : "Состояние проверяется автоматически"}
        </div>
    </div>
}

function ReviewEditor({
    detail,
    pending,
    onExport,
}: {
    detail: WorkflowDetail
    pending: boolean
    onExport: (selections: WorkflowSelection[], unselected: number) => void
}) {
    const [manualFindings, setManualFindings] = useState<WorkflowSelection[]>(() => {
        const detected = new Set(detail.findings.map(selectionKey))
        return detail.selections?.filter(finding => !detected.has(selectionKey(finding))) ?? []
    })
    const [selected, setSelected] = useState(() => detail.selections ?? defaultSelections(detail.findings))
    const [segmentPosition, setSegmentPosition] = useState(0)
    const [category, setCategory] = useState<EntityCategory>(21)
    const [range, setRange] = useState({ start: 0, end: 0 })
    const [filter, setFilter] = useState<"all" | "current" | "selected">("all")
    const [findingCategory, setFindingCategory] = useState<EntityCategory | null>(null)
    const [page, setPage] = useState(0)
    const [notice, setNotice] = useState("")
    const [selectionRequest, setSelectionRequest] = useState<WorkflowSelection | null>(null)
    const textArea = useRef<HTMLTextAreaElement>(null)
    const findingPanel = useRef<HTMLDivElement>(null)
    const segmentId = useId()
    const itemsPerPage = 20

    const segment = detail.segments[segmentPosition]
    const preview = useMemo(() => textPreview(segment?.text ?? ""), [segment?.text])
    const positions = useMemo(() => new Map(detail.segments.map((value, index) => [value.index, index])), [detail.segments])
    const candidates = useMemo(() => {
        const unique = new Map([...detail.findings, ...manualFindings].map(finding => [selectionKey(finding), finding]))

        return [...unique.values()].sort((a, b) =>
            a.segmentIndex - b.segmentIndex || a.start - b.start || b.length - a.length || a.category - b.category)
    }, [detail.findings, manualFindings])
    const selectedKeys = useMemo(() => new Set(selected.map(selectionKey)), [selected])
    const categoryChoices = useMemo(() => legacyCategoryChoices(candidates, selected), [candidates, selected])
    const selectedBySegment = useMemo(() => {
        const result = new Map<number, WorkflowSelection[]>()

        for (const finding of selected) {
            const values = result.get(finding.segmentIndex) ?? []
            values.push(finding)
            result.set(finding.segmentIndex, values)
        }

        return result
    }, [selected])

    const filtered = candidates.filter(finding =>
        (findingCategory === null || finding.category === findingCategory) && (
            filter === "all" ||
            (filter === "current" && finding.segmentIndex === segment?.index) ||
            (filter === "selected" && selectedKeys.has(selectionKey(finding)))))
    const pageCount = Math.max(1, Math.ceil(filtered.length / itemsPerPage))
    const currentPage = Math.min(page, pageCount - 1)
    const visible = filtered.slice(currentPage * itemsPerPage, (currentPage + 1) * itemsPerPage)
    const manualSelection = segment ? {
        segmentIndex: segment.index,
        start: range.start,
        length: range.end - range.start,
        category,
    } : undefined
    const manualValid = Boolean(segment && manualSelection && validSelection(manualSelection, segment))

    useEffect(() => {
        if (selectionRequest && textArea.current) {
            textArea.current.focus()
            textArea.current.setSelectionRange(preview.toDisplay(selectionRequest.start), preview.toDisplay(selectionRequest.start + selectionRequest.length))
            setRange({ start: selectionRequest.start, end: selectionRequest.start + selectionRequest.length })
            setSelectionRequest(null)
        }
    }, [segmentPosition, selectionRequest, preview])

    function moveSegment(position: number) {
        const next = Math.max(0, Math.min(detail.segments.length - 1, position))
        setSegmentPosition(next)
        setRange({ start: 0, end: 0 })

        if (filter === "current") {
            setPage(0)
        }

        if (textArea.current) {
            textArea.current.scrollTop = 0
            textArea.current.setSelectionRange(0, 0)
        }
    }

    function reveal(finding: WorkflowSelection) {
        const position = positions.get(finding.segmentIndex)

        if (position === undefined) {
            return
        }

        moveSegment(position)
        setSelectionRequest(finding)
    }

    function changeSelection(finding: WorkflowSelection, checked: boolean) {
        const conflict = checked && selected.some(item =>
            selectionKey(item) !== selectionKey(finding) && intersects(item, finding))

        const next = toggleSelection(selected, finding, checked)

        if (next.length > selectionLimit) {
            setNotice("Можно выбрать не более 30 000 находок.")
            return
        }

        setSelected(next)
        setNotice(conflict ? "Выбрана эта находка; пересекающиеся диапазоны сняты." : "")
    }

    function selectMode(mode: "all" | "none") {
        if (mode === "none") {
            setSelected([])
            setNotice("")
            return
        }

        const next = defaultSelections(candidates)
        setSelected(next.slice(0, selectionLimit))
        setNotice(next.length > selectionLimit ? "Выбрано максимально допустимое число находок (30 000)." : "")
    }

    function selectCategory(value: EntityCategory, enabled: boolean) {
        const next = selectLegacyCategory(candidates, selected, value, enabled)
        const total = categoryChoices.find(choice => choice.category === value)?.total ?? 0
        const chosen = next.filter(item => item.category === value).length
        setSelected(next)
        setNotice(enabled && chosen < total ? "Часть находок не выбрана из-за пересечений или ограничения объёма выбора. Проверьте отдельные диапазоны ниже." : "")
    }

    function inspectCategory(value: EntityCategory) {
        setFindingCategory(value)
        setFilter("all")
        setPage(0)
        findingPanel.current?.scrollIntoView({ block: "start" })
    }

    function addManual() {
        if (!manualSelection || !manualValid) {
            return
        }

        if (!candidates.some(item => selectionKey(item) === selectionKey(manualSelection))) {
            setManualFindings(items => [...items, manualSelection])
        }

        changeSelection(manualSelection, true)
        setFilter("current")
        setFindingCategory(null)
        setPage(0)
    }

    const unselected = candidates.length - selected.length

    return <section className="anon-review" aria-label="Проверка находок">
        <div className="anon-section-heading">
            <div>
                <h3>Проверьте находки</h3>
                <p>Выберите фрагменты для замены маркерами. Обнаружение может ошибаться: проверьте исходный текст.</p>
            </div>
        </div>
        <CategoryChoices choices={categoryChoices} candidateCount={candidates.length} selectedCount={selected.length}
            pending={pending} serverPolicy={false} onMode={selectMode} onToggle={selectCategory} onInspect={inspectCategory}/>
        {notice && <p className="anon-inline-notice" role="status">{notice}</p>}
        <div className="anon-review-grid">
            <div className="anon-source">
                <div className="anon-source-head">
                    <h4>Исходный документ</h4>
                    <span>Только чтение</span>
                </div>
                {segment ? <>
                    <div className="anon-fragment-controls">
                        <button className="anon-icon-button" type="button" aria-label="Предыдущий фрагмент"
                            disabled={segmentPosition === 0} onClick={() => moveSegment(segmentPosition - 1)}>
                            <Icon name="left"/>
                        </button>
                        <label htmlFor={segmentId}>Фрагмент</label>
                        <input
                            id={segmentId}
                            type="number"
                            min={1}
                            max={detail.segments.length}
                            value={segmentPosition + 1}
                            onChange={event => {
                                const number = event.currentTarget.valueAsNumber
                                if (Number.isInteger(number)) {
                                    moveSegment(number - 1)
                                }
                            }}
                        />
                        <span>из {detail.segments.length}</span>
                        <button className="anon-icon-button" type="button" aria-label="Следующий фрагмент"
                            disabled={segmentPosition === detail.segments.length - 1} onClick={() => moveSegment(segmentPosition + 1)}>
                            <Icon name="right"/>
                        </button>
                    </div>
                    <textarea
                        aria-label="Исходный фрагмент, только чтение"
                        ref={textArea}
                        value={preview.text}
                        readOnly
                        spellCheck={false}
                        autoComplete="off"
                        onSelect={event => setRange({ start: preview.toOriginal(event.currentTarget.selectionStart), end: preview.toOriginal(event.currentTarget.selectionEnd) })}
                    />
                    <div className="anon-manual">
                        <h4>Добавить свою находку</h4>
                        <p>Выделите нужный текст выше и укажите категорию.</p>
                        <div className="anon-manual-row">
                            <select
                                aria-label="Категория новой находки"
                                value={category}
                                disabled={pending}
                                onChange={event => {
                                    const value = Number(event.currentTarget.value)
                                    if (isCategory(value)) {
                                        setCategory(value)
                                    }
                                }}
                            >
                                {Object.entries(categoryLabels).map(([id, name]) =>
                                    <option key={id} value={id}>{name}</option>)}
                            </select>
                            <button type="button" className="anon-outline" disabled={!manualValid || pending} onClick={addManual}>
                                <Icon name="add" size={16}/>Добавить
                            </button>
                        </div>
                        {manualValid && <small>Выделено: {range.end - range.start} ед. UTF-16</small>}
                    </div>
                </> : <p className="anon-panel-empty">Документ не содержит доступных текстовых фрагментов.</p>}
            </div>
            <div ref={findingPanel} className="anon-findings">
                <div className="anon-source-head">
                    <h4>Кандидаты</h4>
                    <select aria-label="Фильтр кандидатов" value={filter} onChange={event => {
                        setFilter(event.currentTarget.value as typeof filter)
                        setPage(0)
                    }}>
                        <option value="all">Все находки</option>
                        <option value="current">Этот фрагмент</option>
                        <option value="selected">Выбранные</option>
                    </select>
                </div>
                <div className="anon-batch-filters">
                    <label>
                        <span>Категория</span>
                        <select aria-label="Фильтр категории" value={findingCategory ?? ""} onChange={event => {
                            const value = Number(event.currentTarget.value)
                            setFindingCategory(isCategory(value) ? value : null)
                            setPage(0)
                        }}>
                            <option value="">Все категории</option>
                            {categoryChoices.map(choice => <option key={choice.category} value={choice.category}>
                                {categoryLabels[choice.category]} ({choice.total.toLocaleString("ru-RU")})
                            </option>)}
                        </select>
                    </label>
                </div>
                {visible.length ? <ul className="anon-finding-list">
                    {visible.map(finding => {
                        const key = selectionKey(finding)
                        const checked = selectedKeys.has(key)
                        const position = positions.get(finding.segmentIndex) ?? 0
                        const source = detail.segments[position]
                        const full = source.text.slice(finding.start, finding.start + finding.length)
                        const value = full.length > 180 ? full.slice(0, 180) + "…" : full
                        const conflict = !checked && (selectedBySegment.get(finding.segmentIndex) ?? []).some(item => intersects(item, finding))

                        return <li key={key} className={checked ? "chosen" : ""}>
                            <input
                                type="checkbox"
                                checked={checked}
                                disabled={pending}
                                aria-label={"Выбрать " + categoryLabels[finding.category] + ", фрагмент " + (position + 1) + ", позиция " + finding.start}
                                onChange={event => changeSelection(finding, event.currentTarget.checked)}
                            />
                            <div className="anon-finding-copy">
                                <b>{value}</b>
                                <span>{categoryLabels[finding.category]} · фрагмент {position + 1}</span>
                                {conflict && <small>Пересекается с выбранной находкой</small>}
                            </div>
                            <button type="button" className="anon-icon-button" title="Показать в тексте"
                                aria-label={"Показать находку в фрагменте " + (position + 1)} onClick={() => reveal(finding)}>
                                <Icon name="right" size={17}/>
                            </button>
                        </li>
                    })}
                </ul> : <p className="anon-panel-empty">{candidates.length
                    ? "Нет находок, соответствующих фильтру."
                    : "Автоматические совпадения не найдены. Проверьте текст самостоятельно."}</p>}
                {pageCount > 1 && <div className="anon-pagination">
                    <button className="anon-icon-button" type="button" aria-label="Предыдущие находки"
                        disabled={currentPage === 0} onClick={() => setPage(currentPage - 1)}><Icon name="left"/></button>
                    <span>{currentPage + 1} из {pageCount}</span>
                    <button className="anon-icon-button" type="button" aria-label="Следующие находки"
                        disabled={currentPage === pageCount - 1} onClick={() => setPage(currentPage + 1)}><Icon name="right"/></button>
                </div>}
            </div>
        </div>
        <div className="anon-review-submit">
            <div>
                <strong>К обезличиванию: {selected.length}</strong>
                <p>{unselected > 0
                    ? "Не включено: " + unselected + ". Невыбранные данные могут остаться в документе."
                    : "Проверьте, что в документе не осталось других чувствительных данных."}</p>
            </div>
            <button className="anon-primary" type="button" disabled={pending || selected.length > selectionLimit} onClick={() => onExport(selected, unselected)}>
                Обезличить документ <Icon name="arrow"/>
            </button>
        </div>
    </section>
}

function safeError(error: unknown): string {
    if (error instanceof ApiProblem) {
        const message = workflowErrorMessage(error.code)

        if (message) {
            return message
        }

        if (error.status === 413) {
            return "Файл слишком большой. Максимальный размер — 4 МиБ."
        }

        if (error.status === 409) {
            return "Состояние задания изменилось или действие недоступно. Проверьте обновлённое состояние."
        }

        return error.message
    }

    return "Не удалось получить подтверждение от сервера. Обновите состояние задания."
}

function stageDescription(summary: WorkflowSummary): string {
    switch (summary.stage) {
        case Stage.Queued:
        case Stage.Scanning:
            return "Ищем кандидаты на замену. Когда анализ завершится, вы сможете проверить их вручную."
        case Stage.ExportQueued:
        case Stage.Exporting:
            return "Формируем обезличенную копию и проверяем результат."
        case Stage.RestoreQueued:
        case Stage.Restoring:
            return "Восстанавливаем значения по маркерам этого задания."
        case Stage.Review:
            return "Анализ завершён. Выберите категории и отдельные находки, затем подтвердите обезличивание. Документ ещё не обезличен."
        case Stage.NeedsReview:
            return "При защитной проверке результата обнаружены возможные необезличенные данные. Требуется повторная проверка находок."
        case Stage.Exported:
            return "Обезличенная копия сформирована. Скачайте файл и проверьте его перед передачей."
        case Stage.Restored:
            return "Восстановленный документ готов к скачиванию."
        case Stage.Failed:
            return "Операция завершилась ошибкой. Если копия была создана ранее, она может оставаться доступной."
        case Stage.Cancelled:
            return "Задание отменено."
    }
}

function downloadFile(blob: Blob, fileName: string) {
    const url = URL.createObjectURL(blob)
    const anchor = document.createElement("a")
    anchor.href = url
    anchor.download = fileName
    document.body.append(anchor)
    anchor.click()
    anchor.remove()
    setTimeout(() => URL.revokeObjectURL(url), 1000)
}

function Workspace({ onSessionExpired }: { onSessionExpired: () => void }) {
    const [jobs, setJobs] = useState<WorkflowSummary[] | null>(null)
    const [selectedId, setSelectedId] = useState<string | null>(null)
    const [detail, setDetail] = useState<WorkflowDetail | BatchMetadata | null>(null)
    const [largeWorkflow, setLargeWorkflow] = useState<boolean | null>(null)
    const [uploads, setUploads] = useState<UploadSession[]>([])
    const [uploadError, setUploadError] = useState("")
    const [listError, setListError] = useState("")
    const [unavailable, setUnavailable] = useState(false)
    const [detailError, setDetailError] = useState("")
    const [actionError, setActionError] = useState("")
    const [pending, setPending] = useState(false)
    const [refreshVersion, setRefreshVersion] = useState(0)
    const [connection, setConnection] = useState<ProgressConnection>("polling")
    const [confirmation, setConfirmation] = useState<Confirmation | null>(null)
    const alive = useRef(true)
    const selectedRef = useRef<string | null>(null)
    const listEpoch = useRef(0)
    const listTicket = useRef(0)
    const uploadTicket = useRef(0)
    const busy = useRef(false)
    const jobsRef = useRef(jobs)
    jobsRef.current = jobs
    const pollDelay = useRef(3500)
    pollDelay.current = unavailable ? 15000 : jobs?.some(job => isActive(job.stage)) ? 3500 : 8000
    const expired = useRef(onSessionExpired)
    expired.current = onSessionExpired

    useEffect(() => {
        alive.current = true
        return () => { alive.current = false }
    }, [])

    const choose = useCallback((id: string | null) => {
        if (selectedRef.current !== id) {
            selectedRef.current = id
            setSelectedId(id)
            setDetail(null)
            setDetailError("")
            setActionError("")
            setConfirmation(null)
        }
    }, [])

    const upsert = useCallback((summary: WorkflowSummary) => {
        setJobs(current => {
            const previous = current?.find(job => job.id === summary.id)

            if (previous && previous.version > summary.version) {
                return current
            }

            return [previous ? mergeProgress(previous, summary) : summary, ...(current ?? []).filter(job => job.id !== summary.id)]
                .sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt))
        })
    }, [])

    const receiveProgress = useCallback((progress: WorkflowProgress) => {
        setJobs(current => current?.map(summary => mergeProgress(summary, progress)) ?? null)
    }, [])

    const readList = useCallback(async (signal?: AbortSignal) => {
        const ticket = ++listTicket.current
        const epoch = listEpoch.current

        try {
            const result = await anonymizationApi.list(signal)

            if (!alive.current || signal?.aborted || ticket !== listTicket.current || epoch !== listEpoch.current) {
                return
            }

            setListError("")
            setUnavailable(false)
            setJobs(current => {
                const previous = new Map(current?.map(job => [job.id, job]))

                return result.map(job => {
                    const old = previous.get(job.id)
                    return old ? mergeProgress(old, job) : job
                }).sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt))
            })

            if (!selectedRef.current || !result.some(job => job.id === selectedRef.current)) {
                choose(result[0]?.id ?? null)
            }
        } catch (error) {
            if (!alive.current || signal?.aborted || ticket !== listTicket.current || epoch !== listEpoch.current) {
                return
            }

            if (error instanceof ApiProblem && error.status === 401) {
                expired.current()
                return
            }

            if (error instanceof ApiProblem && (error.status === 404 || error.status === 503)) {
                setUnavailable(true)
                setJobs(null)
                choose(null)
            }

            setListError(safeError(error))
        }
    }, [choose])


    const readUploads = useCallback(async (signal?: AbortSignal) => {
        const ticket = ++uploadTicket.current

        try {
            const result = await batchApi.uploads(signal)

            if (!alive.current || signal?.aborted || ticket !== uploadTicket.current) {
                return
            }

            setUploads(result)
            setLargeWorkflow(true)
            setUploadError("")
        } catch (error) {
            if (!alive.current || signal?.aborted || ticket !== uploadTicket.current) {
                return
            }

            if (error instanceof ApiProblem && error.status === 401) {
                expired.current()
                return
            }

            // Старый API не знает потоковых загрузок. Только отсутствие маршрута
            // разрешает ограниченный legacy-сценарий; сбой сети не включает его автоматически.
            if (error instanceof ApiProblem && [404, 405, 501].includes(error.status)) {
                setLargeWorkflow(false)
                setUploadError("")
                return
            }

            setUploadError(safeError(error))
        }
    }, [])

    useEffect(() => {
        const abort = new AbortController()

        void readUploads(abort.signal)

        return () => abort.abort()
    }, [readUploads])
    // Опрос списка действует даже без WebSocket и восстанавливает состояние после разрыва связи.
    useEffect(() => {
        const abort = new AbortController()
        let timer: ReturnType<typeof setTimeout> | undefined

        async function poll() {
            await readList(abort.signal)

            if (!abort.signal.aborted) {
                timer = setTimeout(poll, pollDelay.current)
            }
        }

        void poll()

        return () => {
            abort.abort()
            if (timer !== undefined) {
                clearTimeout(timer)
            }
        }
    }, [readList])

    const selected = jobs?.find(job => job.id === selectedId)
    const active = Boolean(selected && isActive(selected.stage))
    const observedStage = selected?.stage
    const observedVersion = active ? undefined : selected?.version

    useEffect(() => {
        setConnection("polling")

        if (selectedId && active) {
            return watchProgress(selectedId, receiveProgress, setConnection)
        }
    }, [selectedId, active, receiveProgress])

    // Пока идёт обработка, приходят только краткие статусы. Исходный текст повторно
    // запрашивается при переходе между этапами или изменении версии в состоянии ревью.
    useEffect(() => {
        if (!selectedId || largeWorkflow === null) {
            return
        }

        const abort = new AbortController()

        async function readDetail(): Promise<WorkflowDetail | BatchMetadata> {
            if (largeWorkflow) {
                const metadata = await batchApi.metadata(selectedId!, abort.signal)

                // Только старое задание в состоянии ревью требует legacy DTO.
                // Новый потоковый сценарий всегда получает метаданные без текста.
                if (metadata.supportsPagedReview || !canReview(metadata.summary.stage)) {
                    return metadata
                }
            }

            return await anonymizationApi.get(selectedId!, abort.signal)
        }

        void readDetail()
            .then(value => {
                if (!alive.current || abort.signal.aborted || selectedRef.current !== selectedId) {
                    return
                }

                setDetail(value)
                setDetailError("")
                upsert(value.summary)
            })
            .catch(error => {
                if (!alive.current || abort.signal.aborted || selectedRef.current !== selectedId) {
                    return
                }

                if (error instanceof ApiProblem && error.status === 401) {
                    expired.current()
                    return
                }

                setDetailError(safeError(error))

                if (error instanceof ApiProblem && error.status === 404) {
                    setDetail(null)
                    void readList()
                }
            })

        return () => abort.abort()
    }, [selectedId, observedStage, observedVersion, refreshVersion, readList, upsert, largeWorkflow])

    async function run(action: () => Promise<void>): Promise<boolean> {
        if (busy.current) {
            return false
        }

        busy.current = true
        setPending(true)
        setActionError("")

        try {
            await action()
            return true
        } catch (error) {
            if (!alive.current) {
                return false
            }

            if (error instanceof ApiProblem && error.status === 401) {
                expired.current()
                return false
            }

            setActionError(safeError(error))

            // При конфликте либо потере ответа сервер мог уже принять действие.
            // Обновляем состояние, но никогда автоматически не повторяем мутацию.
            setRefreshVersion(value => value + 1)
            void readList()
            return false
        } finally {
            busy.current = false
            if (alive.current) {
                setPending(false)
            }
        }
    }

    function acceptSummary(value: WorkflowSummary) {
        if (!alive.current) {
            return
        }

        listEpoch.current++
        upsert(value)
    }

    function upload(file: File, options?: AnalysisOptions) {
        return run(async () => {
            const summary = await anonymizationApi.create(file, options)

            if (alive.current) {
                acceptSummary(summary)
                choose(summary.id)
            }
        })
    }

    function queueExport(selections: WorkflowSelection[], unselected: number) {
        if (!selected || !detail || !canReview(selected.stage) || detail.summary.version !== selected.version) {
            return
        }

        const id = selected.id
        const version = selected.version
        setConfirmation({
            title: "Обезличить документ?",
            text: unselected > 0
                ? "Невыбранные находки (" + unselected + ") могут остаться в файле. Убедитесь, что вы сознательно исключили их из обработки."
                : selections.length === 0
                    ? "Вы не выбрали ни одной находки. Документ может содержать чувствительные данные. Продолжить?"
                    : "Будет сформирована копия с маркерами вместо выбранных диапазонов. Исходные данные сохранятся для восстановления.",
            button: "Начать обезличивание",
            action: () => void run(async () => {
                acceptSummary(await anonymizationApi.export(id, version, selections))
            }),
        })
    }


    function queueBatchExport(review: ReviewState) {
        if (!selected || !detail || !canReview(selected.stage) || detail.summary.version !== selected.version) {
            return
        }

        const id = selected.id
        const version = selected.version
        const unselected = review.candidateCount - review.selectedCount

        setConfirmation({
            title: "Обезличить документ?",
            text: unselected > 0
                ? "Невыбранные находки (" + unselected.toLocaleString("ru-RU") + ") могут остаться в файле. Убедитесь, что вы сознательно исключили их из обработки."
                : review.selectedCount === 0
                    ? "Вы не выбрали ни одной находки. Документ может содержать чувствительные данные. Продолжить?"
                    : "Будет сформирована копия с маркерами вместо выбранных диапазонов. Исходные данные сохранятся для восстановления.",
            button: "Начать обезличивание",
            action: () => void run(async () => {
                acceptSummary(await batchApi.export(id, version, review))
            }),
        })
    }

    function chunkCompleted(summary: WorkflowSummary) {
        acceptSummary(summary)
        choose(summary.id)
    }

    function refreshUploads() {
        void readUploads()
    }
    async function restore(file: File) {
        if (!selected) {
            return false
        }

        const { id, version } = selected

        return run(async () => {
            acceptSummary(await anonymizationApi.restore(id, version, file))
        })
    }

    function cancel() {
        if (!selected || !isActive(selected.stage)) {
            return
        }

        const { id } = selected
        setConfirmation({
            title: "Отменить обработку?",
            text: "Текущий этап остановится. Ранее сформированные результаты остаются в задании, если уже успели сохраниться.",
            button: "Отменить задание",
            danger: true,
            action: () => void run(async () => {
                const latest = jobsRef.current?.find(job => job.id === id)

                if (!latest || !isActive(latest.stage)) {
                    throw new ApiProblem(409, "Обработка уже закончилась.")
                }

                acceptSummary(await anonymizationApi.cancel(id, latest.version))
            }),
        })
    }

    function remove() {
        if (!selected || isActive(selected.stage)) {
            return
        }

        const id = selected.id
        setConfirmation({
            title: "Удалить задание?",
            text: "Исходный документ, сохранённые результаты и соответствия маркеров будут удалены. Восстановить данные по этим маркерам больше не получится.",
            button: "Удалить",
            danger: true,
            action: () => void run(async () => {
                await anonymizationApi.remove(id)

                if (alive.current) {
                    listEpoch.current++
                    setJobs(current => current?.filter(job => job.id !== id) ?? null)
                    choose(null)
                    void readList()
                }
            }),
        })
    }

    function save(kind: "export" | "restored") {
        if (!selected) {
            return
        }

        const id = selected.id
        void run(async () => {
            const file = await anonymizationApi.download(id, kind)

            if (alive.current && selectedRef.current === id) {
                downloadFile(file.blob, file.fileName)
            }
        })
    }

    function refreshReviewMetadata() {
        void readList()
        setRefreshVersion(value => value + 1)
    }

    function refresh() {
        refreshReviewMetadata()
        refreshUploads()
    }

    const currentDetail = detail?.summary.id === selectedId ? detail : null
    const metadataDetail = currentDetail && "supportsPagedReview" in currentDetail ? currentDetail : null
    const pagedDetail = metadataDetail?.supportsPagedReview ? metadataDetail : null
    const legacyDetail = currentDetail && "findings" in currentDetail ? currentDetail : null
    const detailReady = Boolean(selected && currentDetail && currentDetail.summary.version >= selected.version)
    const reviewStateMatches = Boolean(selected && currentDetail && currentDetail.summary.stage === selected.stage)
    const reviewReady = reviewStateMatches && Boolean(selected && currentDetail && currentDetail.summary.version === selected.version)
    const residualMetadata = selected?.stage === Stage.NeedsReview && reviewStateMatches ? pagedDetail : null
    const residualRange = residualMetadata ? residualReviewRange(residualMetadata) : null
    const residualAddedCount = residualMetadata?.residualReviewAddedCount ?? 0
    const legacyExportCounts = legacyDetail?.selections ? {
        selectedCount: legacyDetail.selections.length,
        candidateCount: new Set([...legacyDetail.findings, ...legacyDetail.selections].map(selectionKey)).size,
    } : null
    const exportedReview = selected && !canReview(selected.stage) && currentDetail?.hasExport && detailReady
        ? metadataDetail?.review ?? legacyExportCounts : null
    const canRestore = Boolean(selected && currentDetail?.hasExport && currentDetail.canRestore !== false && (
        selected.stage === Stage.Exported ||
        selected.stage === Stage.Restored ||
        selected.stage === Stage.Failed ||
        selected.stage === Stage.Cancelled
    ))

    return <section className="anon-workspace" aria-labelledby="anon-heading">
        <div className="anon-heading">
            <div>
                <h1 id="anon-heading">Обезличивание<span>.</span></h1>
                <p>Загрузите документ, проверьте найденные данные и получите обратимую обезличенную копию.</p>
            </div>
            <div className="anon-private"><Icon name="shield" size={18}/>Личная рабочая область</div>
        </div>

        {unavailable ? <div className="anon-state">
            <h2>Рабочая область недоступна</h2>
            <p>Обработка документов не подключена или временно недоступна на сервере. Обратитесь к администратору либо повторите запрос позже.</p>
            <button type="button" className="anon-outline" onClick={refresh}><Icon name="refresh"/>Повторить запрос</button>
        </div> : jobs === null ? <div className="anon-state" aria-busy={!listError}>
            <h2>{listError ? "Не удалось загрузить задания" : "Подключаем рабочую область"}</h2>
            <p>{listError || "Получаем список ваших документов…"}</p>
            {listError ? <button type="button" className="anon-outline" onClick={refresh}><Icon name="refresh"/>Повторить запрос</button>
                : <div className="anon-skeleton"><i/><i/><i/></div>}
        </div> : <>
            {listError && <p className="anon-alert" role="alert">{listError} Список может быть устаревшим.</p>}
            <div className="anon-layout">
                <aside className="anon-sidebar" aria-label="Мои задания">
                    {largeWorkflow === true ? <ChunkUpload kind="analysis" sessions={uploads} disabled={pending}
                        onChanged={refreshUploads} onComplete={chunkCompleted} onExpired={onSessionExpired} onLegacyUpload={upload}/>
                        : largeWorkflow === false ? <UploadForm kind="original" pending={pending} onUpload={upload}/>
                        : <div className="anon-upload"><h3>Новый документ</h3>
                            <p>{uploadError || "Проверяем доступность загрузки…"}</p>
                            {uploadError && <button className="anon-outline" type="button" onClick={refreshUploads}>Повторить запрос</button>}
                        </div>}
                    {largeWorkflow !== null && uploadError && <p className="anon-alert" role="alert">{uploadError}</p>}
                    <div className="anon-sidebar-heading">
                        <h2>Мои задания <span>{jobs.length}</span></h2>
                        <button type="button" className="anon-icon-button" title="Обновить список" aria-label="Обновить список"
                            disabled={pending} onClick={refresh}><Icon name="refresh" size={17}/></button>
                    </div>
                    <JobList jobs={jobs} selected={selectedId} pending={pending} choose={choose}/>
                </aside>

                <div className="anon-content">
                    {actionError && <p className="anon-alert" role="alert">{actionError}</p>}
                    {selected ? <article className="anon-job-detail" aria-busy={pending}>
                        <div className="anon-detail-heading">
                            <span className="anon-detail-icon"><Icon name="file" size={30}/></span>
                            <div>
                                <p className="anon-detail-reference">Задание № {selected.id.slice(0, 8)} · {formatDate(selected.createdAt)}</p>
                                <h2>{currentDetail?.fileName ?? "Документ"}</h2>
                            </div>
                            <span className={"anon-status " + statusClass(selected)}>{stageLabels[selected.stage]}</span>
                        </div>
                        <p className="anon-stage-description">{stageDescription(selected)}</p>
                        {active && <ProgressView summary={selected} connection={connection}/>}
                        {selected.stage === Stage.Failed && selected.errorCode &&
                            <div className="anon-alert" role="alert">
                                <p>{workflowErrorMessage(selected.errorCode) ?? ("Код ошибки: " + selected.errorCode)}</p>
                                {selected.errorCode === "anonymization.residual_candidates" &&
                                    <p>Повторная проверка недоступна в текущем состоянии задания. Загрузите исходный документ заново, чтобы проверить находки.</p>}
                            </div>}
                        {selected.stage === Stage.NeedsReview &&
                            <div className="anon-alert anon-residual-warning" role="alert">
                                <strong>Новый файл не опубликован.</strong>
                                {residualAddedCount > 0 &&
                                    <p>Добавлено предложений для проверки: <b>{residualAddedCount.toLocaleString("ru-RU")}</b>. Часть из них могла быть предварительно выбрана согласно текущим правилам.</p>}
                                <p>Проверьте обновлённые находки, при необходимости добавьте свои диапазоны и повторите обезличивание.</p>
                                {residualMetadata?.residualIssuesTruncated &&
                                    <p>Новые предложения ограничены для одной проверки. При следующем обезличивании могут быть обнаружены дополнительные данные.</p>}
                            </div>}
                        {detailError && <div className="anon-alert" role="alert">
                            <p>{detailError}</p>
                            <button className="anon-text-button" type="button" onClick={refresh}>Повторить запрос</button>
                        </div>}

                        {!currentDetail && !detailError && <p className="anon-detail-loading" role="status">Загружаем состояние документа…</p>}

                        {canReview(selected.stage) && pagedDetail?.review && reviewStateMatches &&
                            <BatchReview key={selected.id + ":" + pagedDetail.review.revision}
                                jobId={selected.id} initial={pagedDetail.review} residualRange={residualRange} disabled={pending || Boolean(listError) || !reviewReady}
                                onChanged={refreshReviewMetadata} onExpired={onSessionExpired} onExport={queueBatchExport}/>}

                        {canReview(selected.stage) && legacyDetail && reviewReady &&
                            <ReviewEditor key={selected.id + ":" + legacyDetail.summary.version}
                                detail={legacyDetail} pending={pending || Boolean(listError)} onExport={queueExport}/>}

                        {canReview(selected.stage) && pagedDetail && !pagedDetail.review && reviewReady &&
                            <p className="anon-detail-loading" role="status">Ревью ещё недоступно. Обновите состояние задания.</p>}

                        {canReview(selected.stage) && currentDetail && (!reviewStateMatches || (!pagedDetail?.review && !reviewReady)) &&
                            <p className="anon-detail-loading" role="status">Обновляем находки…</p>}

                        {!active && currentDetail && detailReady && (currentDetail.hasExport || currentDetail.hasRestore) &&
                            <section className="anon-results">
                                <h3>Результаты</h3>
                                {exportedReview && <p className="anon-result-summary">Для обезличивания выбрано {exportedReview.selectedCount.toLocaleString("ru-RU")} из {exportedReview.candidateCount.toLocaleString("ru-RU")} находок.</p>}
                                {currentDetail.hasExport && !canReview(selected.stage) && <p className="anon-result-summary">Чтобы изменить набор скрытых данных, загрузите исходный документ как новое задание. Готовая копия не будет изменена.</p>}
                                {currentDetail.hasExport && <div className="anon-result-row">
                                    <Icon name="file" size={22}/>
                                    <div><strong>{selected.stage === Stage.NeedsReview ? "Предыдущая обезличенная копия" : "Обезличенная копия"}</strong><span>Документ с маркерами вместо выбранных данных</span></div>
                                    {pagedDetail ? <a href={batchApi.downloadHref(selected.id, "export")} download className="anon-outline">
                                        <Icon name="download"/>Скачать
                                    </a> : <button type="button" className="anon-outline" disabled={pending} onClick={() => save("export")}>
                                        <Icon name="download"/>Скачать
                                    </button>}
                                </div>}
                                {currentDetail.hasRestore && <div className="anon-result-row">
                                    <Icon name="file" size={22}/>
                                    <div><strong>Восстановленный документ</strong><span>Последний результат восстановления</span></div>
                                    {pagedDetail ? <a href={batchApi.downloadHref(selected.id, "restored")} download className="anon-outline">
                                        <Icon name="download"/>Скачать
                                    </a> : <button type="button" className="anon-outline" disabled={pending} onClick={() => save("restored")}>
                                        <Icon name="download"/>Скачать
                                    </button>}
                                </div>}
                                {typeof currentDetail.restoreCount === "number" && currentDetail.hasExport &&
                                    <p className="anon-detail-loading">Результатов восстановления: {currentDetail.restoreCount} из 3.</p>}
                                {currentDetail.canRestore === false && currentDetail.hasExport && currentDetail.restoreCount !== 3 &&
                                    <p className="anon-detail-loading">Для этого задания восстановление по маркерам недоступно.</p>}
                                {canRestore && (pagedDetail ? <ChunkUpload key={selected.id + ":restore"} kind="restore"
                                    jobId={selected.id} version={selected.version} sessions={uploads} disabled={pending || Boolean(listError)}
                                    onChanged={refreshUploads} onComplete={chunkCompleted} onExpired={onSessionExpired}/>
                                    : <UploadForm key={selected.id + ":restore"} kind="restore"
                                        pending={pending || Boolean(listError)} onUpload={restore}/>)}
                            </section>}
                        <div className="anon-detail-footer">
                            {active ? <button type="button" className="anon-outline danger" disabled={pending} onClick={cancel}>Отменить обработку</button>
                                : <button type="button" className="anon-outline danger" disabled={pending} onClick={remove}>
                                    <Icon name="trash" size={17}/>Удалить задание
                                </button>}
                        </div>
                    </article> : <div className="anon-empty">
                        <div className="anon-empty-mark" aria-hidden="true">
                            <svg viewBox="0 0 144 116" fill="none">
                                <path d="M37 18h56l17 17v64H37z" fill="#e1e4e6" stroke="#a8afb4"/>
                                <path d="M28 10h56l17 17v64H28z" fill="white" stroke="#959da4"/>
                                <path d="M84 10v17h17" stroke="#a2aab0"/>
                                <path d="M42 37h45M42 49h32M42 71h39" stroke="#b1b8bf" strokeWidth="3" strokeLinecap="round"/>
                                <rect x="39" y="55" width="49" height="10" rx="3" fill="#ff571b"/>
                                <path d="M94 93h27m-13-13v26" stroke="#17191c" strokeWidth="2" strokeLinecap="round"/>
                            </svg>
                        </div>
                        <h2>Начните с документа</h2>
                        <p>После загрузки вы сможете следить за обработкой и проверять найденные данные. Готовые копии появятся здесь.</p>
                    </div>}
                </div>
            </div>
        </>}

        {confirmation && <ConfirmDialog confirmation={confirmation} close={() => setConfirmation(null)}/>}
    </section>
}

export default function Anonymization({
    profile,
    loading,
    onSessionExpired,
}: {
    profile: UserProfile | null
    loading: boolean
    onSessionExpired: () => void
}) {
    if (globalThis.location.protocol !== "https:") {
        return <section className="anon-state">
            <h1>Защищённое подключение<span>.</span></h1>
            <p>Для обработки документов необходим HTTPS. Откройте защищённый адрес этого сервера.</p>
            <a className="anon-outline" href="#/">На главную <Icon name="back"/></a>
        </section>
    }

    if (loading) {
        return <section className="anon-state" aria-busy="true">
            <h1>Обезличивание<span>.</span></h1>
            <p role="status">Проверяем учётную запись…</p>
        </section>
    }

    if (!profile) {
        return <section className="anon-state">
            <h1>Обезличивание<span>.</span></h1>
            <p>Войдите в систему, чтобы загружать документы и получать доступ к своим заданиям.</p>
            <a className="anon-primary" href="#/login">Войти <Icon name="arrow"/></a>
        </section>
    }

    return <Workspace key={profile.id} onSessionExpired={onSessionExpired}/>
}
