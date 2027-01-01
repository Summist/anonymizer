import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react"
import { ApiProblem } from "./identity-api"
import {
    batchApi,
    reviewTextLength,
    type ResidualReviewRange,
    type ReviewItem,
    type ReviewPage,
    type ReviewState,
    type ReviewText,
    type SegmentPage,
} from "./anonymization-batch-api"
import {
    categoryLabels,
    isCategory,
    textPreview,
    validSelection,
    workflowErrorMessage,
    type EntityCategory,
} from "./anonymization-model"

const cursorLimit = 32
type CursorTrail = Array<number | null>
type TextRequest = { index: number; start: number }

function count(value: number): string {
    return value.toLocaleString("ru-RU")
}

function nextCursor(trail: CursorTrail, cursor: number): CursorTrail {
    return [...trail, cursor].slice(-cursorLimit)
}

function errorMessage(error: unknown): string {
    if (error instanceof ApiProblem) {
        return workflowErrorMessage(error.code) ?? error.message
    }

    return "Не удалось получить подтверждение от сервера. Обновите состояние."
}

function Pagination({
    trail,
    next,
    busy,
    change,
}: {
    trail: CursorTrail
    next: number | null
    busy: boolean
    change: (value: CursorTrail) => void
}) {
    return <div className="anon-pagination anon-batch-pager">
        <button className="anon-text-button" type="button" disabled={busy || trail.length === 1 && trail[0] === null}
            onClick={() => change([null])}>К началу</button>
        <button className="anon-outline" type="button" disabled={busy || trail.length === 1}
            onClick={() => change(trail.slice(0, -1))}>Назад</button>
        <button className="anon-outline" type="button" disabled={busy || next === null}
            onClick={() => next !== null && change(nextCursor(trail, next))}>Дальше</button>
    </div>
}

function CandidatePreview({ item }: { item: ReviewItem }) {
    const start = Math.max(0, Math.min(item.preview.length, item.start - item.previewStart))
    const end = Math.min(item.preview.length, start + item.length)

    return <b>
        {item.previewStart > 0 && "…"}
        {item.preview.slice(0, start)}
        {end > start && <mark>{item.preview.slice(start, end)}</mark>}
        {item.preview.slice(end)}
    </b>
}

export default function BatchReview({
    jobId,
    initial,
    residualRange,
    disabled,
    onChanged,
    onExpired,
    onExport,
}: {
    jobId: string
    initial: ReviewState
    residualRange?: ResidualReviewRange | null
    disabled: boolean
    onChanged: () => void
    onExpired: () => void
    onExport: (review: ReviewState) => void
}) {
    const [review, setReview] = useState(initial)
    const [filter, setFilter] = useState<"all" | "selected" | "unselected">("all")
    const [category, setCategory] = useState<EntityCategory | null>(null)
    const [segmentOnly, setSegmentOnly] = useState(false)
    const [findingTrail, setFindingTrail] = useState<CursorTrail>([null])
    const [segmentTrail, setSegmentTrail] = useState<CursorTrail>([null])
    const [findings, setFindings] = useState<ReviewPage | null>(null)
    const [segments, setSegments] = useState<SegmentPage | null>(null)
    const [textRequest, setTextRequest] = useState<TextRequest | null>(null)
    const [window, setWindow] = useState<ReviewText | null>(null)
    const [refresh, setRefresh] = useState(0)
    const [retryVersion, setRetryVersion] = useState(0)
    const [pending, setPending] = useState(false)
    const [findingsLoading, setFindingsLoading] = useState(true)
    const [segmentsLoading, setSegmentsLoading] = useState(true)
    const [textLoading, setTextLoading] = useState(false)
    const [error, setError] = useState("")
    const [notice, setNotice] = useState("")
    const [range, setRange] = useState({ start: 0, end: 0 })
    const [manualCategory, setManualCategory] = useState<EntityCategory>(21)
    const [jump, setJump] = useState("0")
    const [revealed, setRevealed] = useState<ReviewItem | null>(null)
    const textarea = useRef<HTMLTextAreaElement>(null)
    const latest = useRef(review)
    latest.current = review
    const mounted = useRef(true)
    const mutating = useRef(false)
    const callbacks = useRef({ onChanged, onExpired })
    callbacks.current = { onChanged, onExpired }

    useEffect(() => {
        mounted.current = true
        return () => { mounted.current = false }
    }, [])

    const adopt = useCallback((value: ReviewState) => {
        setReview(current => value.revision === current.revision && value.version >= current.version ? value : current)
    }, [])

    useEffect(() => {
        // Другой клиент мог изменить выбор. Мы не откатываем свежий локальный
        // снимок устаревшими метаданными, а при новой версии перечитываем страницу.
        if (initial.revision === latest.current.revision && initial.version > latest.current.version) {
            adopt(initial)
            setRefresh(value => value + 1)
        }
    }, [initial.revision, initial.version, adopt])

    const reportError = useCallback((value: unknown) => {
        if (value instanceof ApiProblem && value.status === 401) {
            callbacks.current.onExpired()
            return
        }

        setError(errorMessage(value))

        if (value instanceof ApiProblem && value.status === 409) {
            callbacks.current.onChanged()
        }
    }, [])

    const findingCursor = findingTrail.at(-1) ?? null
    const segmentCursor = segmentTrail.at(-1) ?? null
    const filteredSegment = segmentOnly ? textRequest?.index : undefined

    useEffect(() => {
        const abort = new AbortController()

        setFindingsLoading(true)

        void batchApi.findings(jobId, {
            revision: initial.revision,
            cursor: findingCursor,
            filter,
            category,
            segmentIndex: filteredSegment,
        }, abort.signal).then(result => {
            if (abort.signal.aborted) {
                return
            }

            adopt(result.review)
            setFindings(result)
        }).catch(value => {
            if (!abort.signal.aborted) {
                setFindings(null)
                reportError(value)
            }
        }).finally(() => {
            if (!abort.signal.aborted) {
                setFindingsLoading(false)
            }
        })

        return () => abort.abort()
    }, [jobId, initial.revision, findingCursor, filter, category, filteredSegment, refresh, adopt, reportError])

    useEffect(() => {
        const abort = new AbortController()

        setSegmentsLoading(true)

        void batchApi.segments(jobId, initial.revision, segmentCursor, abort.signal)
            .then(result => {
                if (abort.signal.aborted) {
                    return
                }

                adopt(result.review)
                setSegments(result)

                if (result.items.length) {
                    setTextRequest(current => current ?? { index: result.items[0].index, start: 0 })
                }
            })
            .catch(value => {
                if (!abort.signal.aborted) {
                    setSegments(null)
                    reportError(value)
                }
            })
            .finally(() => {
                if (!abort.signal.aborted) {
                    setSegmentsLoading(false)
                }
            })

        return () => abort.abort()
    }, [jobId, initial.revision, segmentCursor, retryVersion, adopt, reportError])

    useEffect(() => {
        if (!textRequest) {
            return
        }

        const abort = new AbortController()
        setTextLoading(true)
        setWindow(null)
        setRange({ start: 0, end: 0 })

        void batchApi.text(jobId, textRequest.index, textRequest.start, initial.revision, abort.signal)
            .then(result => {
                if (abort.signal.aborted) {
                    return
                }

                setWindow(result)
                setJump(String(result.start))
            })
            .catch(value => {
                if (!abort.signal.aborted) {
                    reportError(value)
                }
            })
            .finally(() => {
                if (!abort.signal.aborted) {
                    setTextLoading(false)
                }
            })

        return () => abort.abort()
    }, [jobId, initial.revision, textRequest, retryVersion, reportError])

    const preview = useMemo(() => textPreview(window?.text ?? ""), [window?.text])

    useEffect(() => {
        if (!window || !revealed || revealed.segmentIndex !== window.index || !textarea.current) {
            return
        }

        const start = revealed.start - window.start
        const end = Math.min(window.text.length, start + revealed.length)

        if (start >= 0 && start < window.text.length && end > start) {
            textarea.current.focus()
            textarea.current.setSelectionRange(preview.toDisplay(start), preview.toDisplay(end))
            setRange({ start, end })

            if (start + revealed.length > window.text.length) {
                setNotice("Находка длиннее видимого окна. Выбор кандидата сохраняется целиком на сервере.")
            }
        }

        setRevealed(null)
    }, [window, revealed, preview])

    function resetPage() {
        setFindingTrail([null])
    }

    function jumpToResidual() {
        if (!residualRange) {
            return
        }

        setFilter("all")
        setCategory(null)
        setSegmentOnly(false)
        setFindingTrail([residualRange.start === 0 ? null : residualRange.start - 1])
    }

    function chooseSegment(index: number, start = 0) {
        setTextRequest({ index, start })
        setRange({ start: 0, end: 0 })

        if (segmentOnly) {
            resetPage()
        }
    }

    function reveal(item: ReviewItem) {
        setRevealed(item)
        chooseSegment(item.segmentIndex, Math.max(0, item.start - 512))
    }

    async function mutate(action: () => Promise<ReviewState>, success?: string) {
        if (mutating.current || disabled) {
            return
        }

        mutating.current = true
        setPending(true)
        setError("")
        setNotice("")

        try {
            const updated = await action()

            if (!mounted.current) {
                return
            }

            adopt(updated)

            if (filter !== "all") {
                resetPage()
            }

            setRefresh(value => value + 1)
            setNotice(success ?? "")
            callbacks.current.onChanged()
        } catch (value) {
            if (!mounted.current) {
                return
            }

            reportError(value)
            resetPage()
            setRefresh(value => value + 1)
        } finally {
            mutating.current = false

            if (mounted.current) {
                setPending(false)
            }
        }
    }

    function toggle(item: ReviewItem, selected: boolean) {
        void mutate(() => batchApi.select(jobId, latest.current, { changes: [{ id: item.id, selected }] }))
    }

    function selectAll(mode: "all" | "none") {
        void mutate(
            () => batchApi.select(jobId, latest.current, { mode }),
            mode === "all" ? "Сервер применил выбор без пересечений ко всем находкам и сбросил индивидуальные изменения." : "Выбор снят для всего документа.",
        )
    }

    function selectCategory(selected: boolean) {
        if (category === null) {
            return
        }

        void mutate(
            () => batchApi.select(jobId, latest.current, { category, categorySelected: selected }),
            selected ? "Правило категории применено ко всему документу; индивидуальные изменения пересчитаны." : "Категория исключена во всём документе; индивидуальные изменения пересчитаны.",
        )
    }

    const manualSelection = window ? {
        segmentIndex: window.index,
        start: range.start,
        length: range.end - range.start,
        category: manualCategory,
    } : undefined
    const manualValid = Boolean(window && manualSelection &&
        validSelection(manualSelection, { index: window.index, text: window.text }))

    function addManual() {
        if (!window || !manualSelection || !manualValid) {
            return
        }

        const request = { ...manualSelection, start: window.start + manualSelection.start }

        void mutate(async () => {
            const value = await batchApi.manual(jobId, latest.current, request)
            return value.review
        }, "Ручной диапазон добавлен и выбран на сервере.")
    }

    function jumpTo(event: FormEvent<HTMLFormElement>) {
        event.preventDefault()

        const position = Number(jump)

        if (window && Number.isSafeInteger(position) && position >= 0 && position < window.totalLength) {
            chooseSegment(window.index, position)
        }
    }

    const busy = pending || disabled
    const unselected = review.candidateCount - review.selectedCount
    const categoryRule = category === null ? undefined : review.categorySelections?.[category]

    return <section className="anon-review anon-batch-review" aria-label="Проверка находок">
        <div className="anon-section-heading">
            <div>
                <h3>Проверьте находки</h3>
                <p>Выбор сохраняется на сервере. Документ и кандидаты загружаются только отдельными страницами.</p>
            </div>
            <div className="anon-review-count">
                <strong>{count(review.selectedCount)}</strong>
                <span> / {count(review.candidateCount)} выбрано</span>
            </div>
        </div>

        <div className="anon-batch-actions">
            <button type="button" className="anon-outline" disabled={busy || review.candidateCount === 0} onClick={() => selectAll("all")}>
                Выбрать всё без пересечений
            </button>
            <button type="button" className="anon-outline" disabled={busy || review.selectedCount === 0} onClick={() => selectAll("none")}>
                Снять весь выбор
            </button>
            <p>Действует на весь документ и сбрасывает индивидуальные изменения выбора.</p>
        </div>

        {error && <div className="anon-alert" role="alert">
            <p>{error}</p>
            <button type="button" className="anon-text-button" onClick={() => {
                setError("")
                setRefresh(value => value + 1)
                setRetryVersion(value => value + 1)
                callbacks.current.onChanged()
            }}>Обновить состояние</button>
        </div>}
        {notice && <p className="anon-inline-notice" role="status">{notice}</p>}

        <div className="anon-review-grid">
            <div className="anon-source">
                <div className="anon-source-head">
                    <h4>Исходный документ</h4>
                    <span>{count(review.segmentCount)} фрагментов</span>
                </div>

                <div className="anon-segment-picker">
                    <label>
                        <span>Фрагмент</span>
                        <select
                            aria-label="Текстовый фрагмент"
                            disabled={segmentsLoading || !segments?.items.length}
                            value={textRequest?.index ?? ""}
                            onChange={event => {
                                const index = Number(event.currentTarget.value)

                                if (Number.isSafeInteger(index) && index >= 0) {
                                    chooseSegment(index)
                                }
                            }}
                        >
                            {textRequest && !segments?.items.some(item => item.index === textRequest.index) &&
                                <option value={textRequest.index}>Фрагмент № {count(textRequest.index + 1)}</option>}
                            {!textRequest && <option value="">Выберите фрагмент</option>}
                            {segments?.items.map(item => <option value={item.index} key={item.index}>
                                № {count(item.index + 1)} · {count(item.length)} символов
                            </option>)}
                        </select>
                    </label>
                    <Pagination trail={segmentTrail} next={segments?.nextCursor ?? null}
                        busy={segmentsLoading} change={setSegmentTrail}/>
                </div>

                {textLoading ? <p className="anon-panel-empty" role="status">Загружаем ограниченное текстовое окно…</p>
                    : window ? <>
                        <div className="anon-text-window-controls">
                            <span>{count(window.start + (window.text.length ? 1 : 0))}–{count(window.start + window.text.length)} из {count(window.totalLength)}</span>
                            <div>
                                <button type="button" className="anon-outline" disabled={window.start === 0}
                                    onClick={() => chooseSegment(window.index, Math.max(0, window.start - reviewTextLength))}>Назад</button>
                                <button type="button" className="anon-outline"
                                    disabled={window.start + window.text.length >= window.totalLength}
                                    onClick={() => chooseSegment(window.index, window.start + window.text.length)}>Дальше</button>
                            </div>
                        </div>
                        {window.totalLength > reviewTextLength && <form className="anon-jump" onSubmit={jumpTo}>
                            <label>Позиция в тексте
                                <input type="number" min={0} max={Math.max(0, window.totalLength - 1)} value={jump}
                                    onChange={event => setJump(event.currentTarget.value)}/>
                            </label>
                            <button type="submit" className="anon-outline">Перейти</button>
                        </form>}
                        <textarea
                            aria-label="Исходный фрагмент, только чтение"
                            ref={textarea}
                            value={preview.text}
                            readOnly
                            spellCheck={false}
                            autoComplete="off"
                            onSelect={event => setRange({
                                start: preview.toOriginal(event.currentTarget.selectionStart),
                                end: preview.toOriginal(event.currentTarget.selectionEnd),
                            })}
                        />
                        <div className="anon-manual">
                            <h4>Добавить свою находку</h4>
                            <p>Выделите текст в текущем окне. Точные координаты передаются серверу.</p>
                            <div className="anon-manual-row">
                                <select aria-label="Категория новой находки" value={manualCategory} disabled={busy}
                                    onChange={event => {
                                        const value = Number(event.currentTarget.value)
                                        if (isCategory(value)) {
                                            setManualCategory(value)
                                        }
                                    }}>
                                    {Object.entries(categoryLabels).map(([id, name]) =>
                                        <option key={id} value={id}>{name}</option>)}
                                </select>
                                <button type="button" className="anon-outline" disabled={!manualValid || busy} onClick={addManual}>Добавить</button>
                            </div>
                            {manualValid && <small>Выделено: {count(range.end - range.start)} ед. UTF-16</small>}
                        </div>
                    </> : <p className="anon-panel-empty">Выберите текстовый фрагмент.</p>}
            </div>

            <div className="anon-findings">
                <div className="anon-source-head">
                    <h4>Кандидаты</h4>
                    <span>{findings ? count(findings.totalCount) + " по фильтру" : "Страницы"}</span>
                </div>
                {residualRange && <div className="anon-residual-jump">
                    <p>Дополнительные находки выделены в списке. Проверьте их перед повторной обработкой.</p>
                    <button className="anon-outline" type="button" disabled={busy || findingsLoading}
                        onClick={jumpToResidual}>К новым находкам ({count(residualRange.end - residualRange.start)})</button>
                </div>}
                <div className="anon-batch-filters">
                    <label>
                        <span>Выбор</span>
                        <select aria-label="Фильтр кандидатов" value={filter}
                            onChange={event => {
                                setFilter(event.currentTarget.value as typeof filter)
                                resetPage()
                            }}>
                            <option value="all">Все находки</option>
                            <option value="selected">Выбранные</option>
                            <option value="unselected">Невыбранные</option>
                        </select>
                    </label>
                    <label>
                        <span>Категория</span>
                        <select aria-label="Фильтр категории" value={category ?? ""}
                            onChange={event => {
                                const value = Number(event.currentTarget.value)
                                setCategory(isCategory(value) ? value : null)
                                resetPage()
                            }}>
                            <option value="">Все категории</option>
                            {Object.entries(categoryLabels).map(([id, name]) =>
                                <option key={id} value={id}>{name}{review.categoryCounts?.[Number(id) as EntityCategory] !== undefined ? " (" + count(review.categoryCounts[Number(id) as EntityCategory]!) + ")" : ""}</option>)}
                        </select>
                    </label>
                    <label className="anon-segment-filter">
                        <input type="checkbox" checked={segmentOnly} disabled={!textRequest}
                            onChange={event => {
                                setSegmentOnly(event.currentTarget.checked)
                                resetPage()
                            }}/>
                        Только открытый фрагмент
                    </label>
                </div>

                {category !== null && <div className="anon-category-actions">
                    <strong>{categoryLabels[category]}{review.categoryCounts?.[category] !== undefined ? " · " + count(review.categoryCounts[category]!) : ""}</strong>
                    <p>Применяется ко всей категории и пересчитывает выбор без пересечений. Индивидуальные изменения сбрасываются.</p>
                    <div>
                        <button className={"anon-outline " + (categoryRule === true ? "chosen" : "")} type="button" aria-pressed={categoryRule === true} disabled={busy} onClick={() => selectCategory(true)}>Скрывать категорию</button>
                        <button className={"anon-outline " + (categoryRule === false ? "chosen" : "")} type="button" aria-pressed={categoryRule === false} disabled={busy} onClick={() => selectCategory(false)}>Не скрывать категорию</button>
                    </div>
                </div>}

                {findingsLoading ? <p className="anon-panel-empty" role="status">Загружаем страницу кандидатов…</p>
                    : findings?.items.length ? <ul className="anon-finding-list">
                        {findings.items.map(item => <li key={item.id} className={item.selected ? "chosen" : ""}>
                            <input type="checkbox" checked={item.selected} disabled={busy}
                                aria-label={"Выбрать " + categoryLabels[item.category] + ", фрагмент " + (item.segmentIndex + 1) + ", позиция " + item.start}
                                onChange={event => toggle(item, event.currentTarget.checked)}/>
                            <div className="anon-finding-copy">
                                <CandidatePreview item={item}/>
                                <span>{categoryLabels[item.category]} · фрагмент {count(item.segmentIndex + 1)}</span>
                                {residualRange && item.id >= residualRange.start && item.id < residualRange.end &&
                                    <small className="anon-residual-tag">Дополнительная находка</small>}
                                {item.overlapsSelected && !item.selected && <small>Пересекается с выбранной находкой</small>}
                            </div>
                            <button type="button" className="anon-outline anon-reveal"
                                aria-label={"Показать находку № " + item.id + " в тексте"}
                                onClick={() => reveal(item)}><svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true"><path d="M4 12h16m-6-6 6 6-6 6"/></svg></button>
                        </li>)}
                    </ul> : <p className="anon-panel-empty">{review.candidateCount
                        ? "Нет совпадений по текущему фильтру."
                        : "Автоматические совпадения не найдены. Проверьте текст самостоятельно."}</p>}

                <Pagination trail={findingTrail} next={findings?.nextCursor ?? null}
                    busy={findingsLoading || busy} change={setFindingTrail}/>
            </div>
        </div>

        <div className="anon-review-submit">
            <div>
                <strong>К обезличиванию: {count(review.selectedCount)}</strong>
                <p>{unselected > 0
                    ? "Не включено: " + count(unselected) + ". Невыбранные чувствительные данные могут остаться в документе."
                    : "Проверьте, что в документе не осталось других чувствительных данных."}</p>
            </div>
            <button type="button" className="anon-primary" disabled={busy || findingsLoading}
                onClick={() => onExport(latest.current)}>Обезличить документ</button>
        </div>
    </section>
}
