import { HubConnectionBuilder, HttpTransportType, LogLevel, type HubConnection } from "@microsoft/signalr"
import { anonymizationApi } from "./anonymization-api"
import { parseProgress, parseSummary, type WorkflowProgress } from "./anonymization-model"

export type ProgressConnection = "connecting" | "live" | "polling"

/**
 * Подписывается только на выбранное задание. При обрыве получает свежий CSRF
 * для нового подключения; HTTP-опрос работает независимо от WebSocket.
 */
export function watchProgress(
    id: string,
    onProgress: (progress: WorkflowProgress) => void,
    onConnection: (state: ProgressConnection) => void,
): () => void {
    let closed = false
    let connection: HubConnection | undefined
    let retryTimer: ReturnType<typeof setTimeout> | undefined

    function retry() {
        if (closed) {
            return
        }

        onConnection("polling")

        if (retryTimer === undefined) {
            retryTimer = setTimeout(() => {
                retryTimer = undefined
                void connect()
            }, 8000)
        }
    }

    async function connect() {
        if (closed) {
            return
        }

        onConnection("connecting")

        let current: HubConnection | undefined
        try {
            const token = await anonymizationApi.csrfToken()

            if (closed) {
                return
            }

            current = new HubConnectionBuilder()
                .withUrl("/hubs/anonymization", {
                    transport: HttpTransportType.WebSockets,
                    withCredentials: true,
                    headers: { "X-CSRF-TOKEN": token },
                })
                .configureLogging(LogLevel.None)
                .build()

            connection = current

            current.on("Progress", (value: unknown) => {
                if (closed || current !== connection) {
                    return
                }

                try {
                    const progress = parseProgress(value)

                    if (progress.id === id) {
                        onProgress(progress)
                    }
                } catch {
                    // Повреждённые или неизвестные пакеты не заменяют состояние из HTTP.
                }
            })

            current.onclose(() => {
                if (connection === current) {
                    connection = undefined
                    retry()
                }
            })

            await current.start()

            if (closed || connection !== current) {
                await current.stop()
                return
            }

            const snapshot = parseSummary(await current.invoke<unknown>("Subscribe", id))

            if (closed || connection !== current) {
                await current.stop()
                return
            }

            if (snapshot.id !== id) {
                throw new Error("Сервер подтвердил другое задание.")
            }

            onProgress(snapshot)
            onConnection("live")
        } catch {
            if (current && connection === current) {
                connection = undefined
            }

            if (current) {
                await current.stop().catch(() => undefined)
            }

            retry()
        }
    }

    void connect()

    return () => {
        closed = true

        if (retryTimer !== undefined) {
            clearTimeout(retryTimer)
        }

        const current = connection
        connection = undefined
        void current?.stop().catch(() => undefined)
    }
}
