import { useEffect, useId, useRef, useState, type FormEvent } from "react"
import { ApiProblem } from "./identity-api"
import { batchApi, chunkTransport } from "./anonymization-batch-api"
import {
    maxUploadBytes,
    runUploadQueue,
    uploadStream,
    type AnalysisOptions,
    type UploadLimits,
    isLegacyDocument,
    streamingExtensions,
    validateStreamingDocument,
    type UploadKind,
    type UploadProgress,
    type UploadSession,
} from "./upload-stream"
import { AnalysisChoices, initialAnalysis } from "./CategoryChoices"
import { documentExtensions, validateDocument, workflowErrorMessage, type WorkflowSummary } from "./anonymization-model"

type Props = {
    kind: UploadKind
    jobId?: string
    version?: number
    sessions: UploadSession[]
    disabled: boolean
    onChanged: () => void
    onComplete: (summary: WorkflowSummary) => void
    onExpired: () => void
    onLegacyUpload?: (file: File, options?: AnalysisOptions) => Promise<boolean>
}

function size(value: number): string {
    if (value >= 1024 * 1024 * 1024) {
        return new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 2 }).format(value / (1024 * 1024 * 1024)) + " ГиБ"
    }

    if (value >= 1024 * 1024) {
        return new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 1 }).format(value / (1024 * 1024)) + " МиБ"
    }

    if (value >= 1024) {
        return new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 1 }).format(value / 1024) + " КиБ"
    }

    return value + " Б"
}

function message(error: unknown): string {
    if (error instanceof ApiProblem) {
        return workflowErrorMessage(error.code) ?? error.message
    }

    return error instanceof Error ? error.message : "Не удалось подтвердить загрузку."
}

export default function ChunkUpload({
    kind,
    jobId,
    version,
    sessions,
    disabled,
    onChanged,
    onComplete,
    onExpired,
    onLegacyUpload,
}: Props) {
    const inputId = useId()
    const issueId = useId()
    const input = useRef<HTMLInputElement>(null)
    const controller = useRef<AbortController | null>(null)
    const mounted = useRef(true)
    const [files, setFiles] = useState<File[]>([])
    const [options, setOptions] = useState(initialAnalysis)
    const [limits, setLimits] = useState<UploadLimits | null>(null)
    const [transfers, setTransfers] = useState<string[]>([])
    const file = files[0]
    const [session, setSession] = useState<UploadSession | null>(null)
    const [issue, setIssue] = useState("")
    const [notice, setNotice] = useState("")
    const [progress, setProgress] = useState<UploadProgress | null>(null)
    const [running, setRunning] = useState(false)
    const [removing, setRemoving] = useState<string | null>(null)
    const [deleteConfirm, setDeleteConfirm] = useState<string | null>(null)
    const restore = kind === "restore"
    const uploadLimit = limits?.maxUploadBytes ?? maxUploadBytes
    const activeUploads = sessions.filter(item =>
        !item.completed && item.kind === kind && (kind === "analysis" || item.jobId === jobId))

    useEffect(() => {
        mounted.current = true
        const request = new AbortController()

        // Старый сервер продолжает принимать один файл без предварительного выбора.
        void batchApi.limits(request.signal).then(result => {
            if (!request.signal.aborted) setLimits(result)
        }).catch(error => {
            if (!request.signal.aborted && !(error instanceof ApiProblem && error.status === 404)) {
                setNotice("Не удалось получить лимиты. Доступна загрузка одного файла.")
            }
        })

        return () => {
            request.abort()
            mounted.current = false
            controller.current?.abort()
        }
    }, [])

    function clearFile() {
        setFiles([])
        setTransfers([])

        if (input.current) {
            input.current.value = ""
        }
    }

    function chooseResume(value: UploadSession) {
        setSession(value)
        clearFile()
        setProgress(null)
        setIssue("")
        setNotice("Выберите тот же файл, чтобы продолжить. Перед передачей сверим уже загруженные части.")
        setDeleteConfirm(null)
    }

    function chooseNew() {
        setSession(null)
        clearFile()
        setProgress(null)
        setIssue("")
        setNotice("")
        setDeleteConfirm(null)
    }

    async function submit(event: FormEvent<HTMLFormElement>) {
        event.preventDefault()

        if (!file || selectedIssue || running || disabled || controller.current) {
            return
        }

        if (files.length > 1 && limits) {
            await submitQueue(limits.maxParallelUploads)
            return
        }

        if (!session && !restore && onLegacyUpload && isLegacyDocument(file)) {
            if (await onLegacyUpload(file, limits ? options : undefined)) {
                clearFile()
            }
            return
        }

        const abort = new AbortController()

        controller.current = abort
        setRunning(true)
        setIssue("")
        setNotice("")

        try {
            let current = session

            if (!current) {
                current = await batchApi.begin({
                    fileName: file.name,
                    totalBytes: file.size,
                    kind,
                    ...(!restore && limits ? options : {}),
                    jobId,
                    version,
                }, abort.signal)

                if (mounted.current) {
                    setSession(current)
                    onChanged()
                }
            }

            const result = await uploadStream(file, current, chunkTransport, {
                signal: abort.signal,
                onProgress: value => {
                    if (mounted.current) {
                        setProgress(value)
                    }
                },
            })

            if (!mounted.current) {
                return
            }

            setSession(null)
            setProgress(null)
            clearFile()
            onComplete(result)
        } catch (error) {
            if (!mounted.current) {
                return
            }

            if (abort.signal.aborted) {
                setNotice("Передача приостановлена. Уже сохранённые части можно использовать при возобновлении.")
            } else if (error instanceof ApiProblem && error.status === 401) {
                onExpired()
            } else {
                setIssue(message(error))
                setNotice("Проверьте список незавершённых загрузок перед повтором. При обрыве связи последняя часть могла быть сохранена.")
            }
        } finally {
            if (controller.current === abort) {
                controller.current = null
            }

            if (mounted.current) {
                setRunning(false)
                onChanged()
            }
        }
    }

    async function submitQueue(limit: number) {
        const abort = new AbortController()
        controller.current = abort
        setRunning(true)
        setIssue("")
        setNotice("")
        setTransfers(files.map(() => "Ожидает передачи"))

        function update(index: number, label: string) {
            if (mounted.current) {
                setTransfers(previous => previous.map((entry, position) => position === index ? label : entry))
            }
        }

        // Создание сеанса, чтение состояния и завершение имеют общий бюджет тяжёлых
        // запросов. Упорядочиваем только их, оставляя передачу блоков параллельной.
        let pending: Promise<void> = Promise.resolve()
        function schedule<T>(action: () => Promise<T>): Promise<T> {
            const next = pending.then(() => {
                abort.signal.throwIfAborted()
                return action()
            })
            pending = next.then(() => undefined, () => undefined)
            return next
        }

        try {
            const results = await runUploadQueue(files, limit, abort.signal, async (document, index) => {
                try {
                    const current = await schedule(() => batchApi.begin({
                        fileName: document.name,
                        totalBytes: document.size,
                        kind: "analysis",
                        ...options,
                    }, abort.signal))

                    const summary = await uploadStream(document, current, {
                        ...chunkTransport,
                        status: (id, signal) => schedule(() => chunkTransport.status(id, signal)),
                        complete: (id, signal) => schedule(() => chunkTransport.complete(id, signal)),
                    }, {
                        signal: abort.signal,
                        onProgress: value => update(index, value.phase === "completing"
                            ? "Создаём задание"
                            : Math.floor(value.confirmedBytes / value.totalBytes * 100) + "%"),
                    })

                    update(index, "Загружен")
                    if (mounted.current) onComplete(summary)
                } catch (error) {
                    if (error instanceof ApiProblem && error.status === 401) {
                        abort.abort()
                        if (mounted.current) onExpired()
                    }

                    update(index, abort.signal.aborted ? "Приостановлен" : message(error))
                    throw error
                }
            })

            if (!mounted.current) return

            const completed = results.filter(result => result.status === "fulfilled").length
            const failures = results.flatMap((result, index) =>
                result.status === "rejected" && !abort.signal.aborted ? [files[index].name + " — " + message(result.reason)] : [])

            setIssue(failures.join(" · "))
            setNotice("Загружено " + completed + " из " + files.length + "." + (completed < files.length
                ? " Возобновите начатые загрузки из списка. Файлы, которые не начали передаваться, выберите заново."
                : ""))
            clearFile()
        } finally {
            controller.current = null
            if (mounted.current) {
                setRunning(false)
                onChanged()
            }
        }
    }

    async function discard(id: string) {
        if (running || removing || disabled) {
            return
        }

        setRemoving(id)
        setDeleteConfirm(null)
        setIssue("")

        try {
            await batchApi.abortUpload(id)

            if (session?.id === id) {
                chooseNew()
            }

            setNotice("Незавершённая загрузка удалена.")
        } catch (error) {
            if (error instanceof ApiProblem && error.status === 401) {
                onExpired()
            } else if (mounted.current) {
                setIssue(message(error))
            }
        } finally {
            if (mounted.current) {
                setRemoving(null)
                onChanged()
            }
        }
    }

    function selectionIssue(): string | null {
        if (!restore && !session && limits && !options.analyzeCategories.length) {
            return "Выберите хотя бы одну категорию для поиска."
        }

        if (files.length > 1) {
            if (files.some(isLegacyDocument)) return "Загрузите документ DOCX отдельно."
            for (const document of files) {
                const problem = validateStreamingDocument(document, uploadLimit)
                if (problem) return document.name + " — " + problem
            }
        }

        return null
    }

    const selectedIssue = selectionIssue() ?? (file
        ? (!session && !restore && onLegacyUpload && isLegacyDocument(file) ? validateDocument(file) : validateStreamingDocument(file, uploadLimit)) ??
            (session && (file.name !== session.fileName || file.size !== session.totalBytes)
                ? "Имя и размер должны совпадать с прерванной загрузкой." : null)
        : null)

    const transfer = progress?.phase === "checking"
        ? { value: progress.verifiedBytes, max: progress.confirmedBytes, label: "Проверка сохранённых частей" }
        : progress
            ? { value: progress.confirmedBytes, max: progress.totalBytes, label: progress.phase === "completing" ? "Фиксируем загрузку" : "Передача файла" }
            : null

    return <form className={"anon-upload anon-chunk-upload " + (restore ? "restore-upload" : "")} onSubmit={submit}>
        <h3>{restore ? "Восстановить данные" : "Новый документ"}</h3>
        <p>{restore
            ? `TXT, MD, CSV или XLSX с маркерами этого задания. До ${size(uploadLimit)}.`
            : `TXT, MD, CSV, XLSX — до ${size(uploadLimit)} на файл. DOCX до 4 МиБ загружайте отдельно.`}</p>
        {!restore && !session && limits && <>
            <p>Параллельно до {limits.maxParallelUploads} файлов. Общий объём хранилища — {size(limits.maxStorageBytes)}.</p>
            <AnalysisChoices value={options} disabled={disabled || running} onChange={setOptions}/>
        </>}

        {activeUploads.length > 0 && <div className="anon-resume-list">
            <h4>Незавершённые загрузки</h4>
            {activeUploads.map(item => <div key={item.id} className={"anon-resume-item " + (session?.id === item.id ? "chosen" : "")}>
                <b>{item.fileName}</b>
                <span>{size(item.nextOffset)} из {size(item.totalBytes)}</span>
                {deleteConfirm === item.id ? <div className="anon-resume-confirm">
                    <p>Удалить уже переданные части?</p>
                    <div className="anon-resume-actions">
                        <button className="anon-text-button" type="button" onClick={() => setDeleteConfirm(null)}>Назад</button>
                        <button className="anon-outline danger" type="button" onClick={() => void discard(item.id)}>Удалить</button>
                    </div>
                </div> : <div className="anon-resume-actions">
                    <button className="anon-text-button" type="button" disabled={disabled || running || Boolean(removing)} onClick={() => chooseResume(item)}>
                        Возобновить
                    </button>
                    <button className="anon-text-button" type="button" disabled={disabled || running || Boolean(removing)} onClick={() => setDeleteConfirm(item.id)}>
                        Удалить
                    </button>
                </div>}
            </div>)}
        </div>}

        {session && <div className="anon-upload-resume">
            <span>Возобновление</span>
            <b>{session.fileName}</b>
            <button type="button" className="anon-text-button" disabled={running || disabled} onClick={chooseNew}>
                Выбрать другой документ
            </button>
        </div>}

        <div className="anon-file-control">
            <input
                id={inputId}
                ref={input}
                className="anon-file-input"
                type="file"
                multiple={!restore && !session && Boolean(limits)}
                accept={restore || session ? streamingExtensions : documentExtensions}
                disabled={running || disabled || Boolean(removing)}
                aria-describedby={issue || selectedIssue ? issueId : undefined}
                aria-invalid={Boolean(issue || selectedIssue)}
                onChange={event => {
                    setFiles(Array.from(event.currentTarget.files ?? []))
                    setNotice("")
                    setTransfers([])
                    setIssue("")
                }}
            />
            <label htmlFor={inputId} className="anon-file-label">
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true">
                    <path d="M5 3h9l5 5v13H5zM14 3v6h6M8 13h8m-8 4h6"/>
                </svg>
                <span>{files.length > 1 ? "Выбрано файлов — " + files.length :
                    file?.name ?? (session ? "Выберите тот же файл" : !restore && limits ? "Выберите файлы" : "Выберите файл")}</span>
                <span className="anon-file-action">Обзор</span>
            </label>
        </div>

        {files.length > 1 ? <ol className="anon-transfer-list">
            {files.map((document, index) => <li key={index}>
                <span>{document.name}</span>
                <span>{transfers[index] ?? size(document.size)}</span>
            </li>)}
        </ol> : file && !selectedIssue && <p className="anon-upload-size">{size(file.size)}</p>}
        {(selectedIssue || issue) && <p className="anon-field-error" role="alert" id={issueId}>{selectedIssue || issue}</p>}
        {notice && <p className="anon-inline-notice" role="status">{notice}</p>}

        {transfer && <div className="anon-upload-transfer">
            <div>
                <strong>{transfer.label}</strong>
                <span>{size(transfer.value)} из {size(transfer.max)}</span>
            </div>
            <progress max={Math.max(1, transfer.max)} value={transfer.value} aria-label={transfer.label}/>
            {progress?.phase === "uploading" && <p>Подтверждено {Math.floor(progress.confirmedBytes / progress.totalBytes * 100)}%</p>}
        </div>}

        {running
            ? <button className="anon-outline" type="button" onClick={() => controller.current?.abort()}>Приостановить</button>
            : <button className="anon-primary" type="submit" disabled={disabled || !file || Boolean(selectedIssue) || Boolean(removing)}>
                {session ? "Продолжить загрузку" : restore ? "Начать восстановление" : "Начать анализ"}
            </button>}
    </form>
}
