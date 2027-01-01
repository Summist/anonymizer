import { useState, useEffect, useRef, type FormEvent } from "react"
import { identityApi, ApiProblem, type Session, type UserProfile, type UserRole, type UserAccountInput } from "./identity-api"
import "./account.css"

type Props = {
  profile: UserProfile | null
  loading: boolean
  onSignedOut: () => void
}

type Tab = "Профиль" | "Сессии" | "Безопасность" | "Администрирование"
type Notice = { error: boolean; text: string }
type Confirmation = { title: string; detail: string; action: () => Promise<void> }

const formatter = new Intl.DateTimeFormat("ru-RU", { dateStyle: "medium", timeStyle: "short" })

function date(value: string | null) {
  const d = value ? new Date(value) : null
  return d && Number.isFinite(d.getTime()) ? formatter.format(d) : "Нет сведений"
}

function text(data: FormData, key: string) {
  const value = data.get(key)
  return typeof value === "string" ? value : ""
}

function message(error: unknown) {
  if (error instanceof ApiProblem) {
    const details = Object.values(error.errors).flat()
    return details.length ? Array.from(new Set(details)).join(" ") : error.message
  }

  return "Не удалось выполнить запрос. Проверьте соединение и попробуйте снова."
}

function Field({ label, name, type = "text", required = true, min, max, autoComplete = "off", placeholder }: {
  label: string
  name: string
  type?: "text" | "email" | "password"
  required?: boolean
  min?: number
  max?: number
  autoComplete?: string
  placeholder?: string
}) {
  return (
    <label className="account-field">
      <span>{label}{!required && <small> (необязательно)</small>}</span>
      <input name={name} type={type} required={required} minLength={min} maxLength={max}
        autoComplete={autoComplete} placeholder={placeholder} spellCheck={false} />
    </label>
  )
}

function SectionTitle({ number, title, description }: { number: string; title: string; description: string }) {
  return (
    <div className="account-section-title">
      <span className="account-number">{number}</span>
      <div><h2>{title}<span>.</span></h2><p>{description}</p></div>
    </div>
  )
}

function SessionList({ sessions, busy, onRevoke }: {
  sessions: readonly Session[]
  busy: boolean
  onRevoke: (session: Session) => void
}) {
  if (!sessions.length) {
    return <p className="account-empty">Активных сессий нет.</p>
  }

  return (
    <ul className="account-session-list">
      {sessions.map((session) => (
        <li key={session.sessionId} className={"account-session" + (session.isCurrent ? " current" : "")}>
          <div className="account-session-icon" aria-hidden="true">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5">
              <rect x="3" y="4" width="18" height="13" rx="2" />
              <path d="M8 21h8m-4-4v4" strokeLinecap="round" />
            </svg>
          </div>
          <div className="account-session-data">
            <h3>{session.userAgent || "Устройство не определено"}</h3>
            {session.isCurrent && <span className="account-tag"><i />Текущая сессия</span>}
            <dl className="account-details">
              <div><dt>IP-адрес</dt><dd className="account-mono">{session.ipAddress || "Нет сведений"}</dd></div>
              <div><dt>Создана</dt><dd>{date(session.createdAtUtc)}</dd></div>
              <div><dt>Последняя активность</dt><dd>{date(session.lastActivityAtUtc)}</dd></div>
              <div><dt>Истекает</dt><dd>{date(session.expiresAtUtc)}</dd></div>
            </dl>
            <span className="account-session-id account-mono">{session.sessionId}</span>
          </div>
          <button className="account-outline account-revoke" disabled={busy} type="button" onClick={() => onRevoke(session)}>
            {session.isCurrent ? "Выйти" : "Завершить"}
          </button>
        </li>
      ))}
    </ul>
  )
}

function ConfirmDialog({ confirmation, cancel, confirm }: {
  confirmation: Confirmation
  cancel: () => void
  confirm: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    const element = dialog.current
    element?.showModal()
    return () => { if (element?.open) element.close() }
  }, [])

  return (
    <dialog ref={dialog} className="account-dialog" aria-labelledby="account-dialog-title" aria-describedby="account-dialog-detail"
      onCancel={(event) => { event.preventDefault(); cancel() }}>
      <div className="account-dialog-mark" aria-hidden="true">!</div>
      <h2 id="account-dialog-title">{confirmation.title}<span>.</span></h2>
      <p id="account-dialog-detail">{confirmation.detail}</p>
      <div className="account-button-row">
        <button type="button" className="account-outline" autoFocus onClick={cancel}>Отмена</button>
        <button type="button" className="primary account-confirm" onClick={confirm}>Подтвердить</button>
      </div>
    </dialog>
  )
}

export default function Account({ profile, loading, onSignedOut }: Props) {
  const [tab, setTab] = useState<Tab>("Профиль")
  const [notice, setNotice] = useState<Notice | null>(null)
  const [busy, setBusy] = useState(false)
  const busyRef = useRef(false)
  const [confirmation, setConfirmation] = useState<Confirmation | null>(null)
  const [sessions, setSessions] = useState<Session[] | null>(null)
  const [ownLoading, setOwnLoading] = useState(false)
  const [revision, setRevision] = useState(0)
  const [selectedUser, setSelectedUser] = useState<string | null>(null)
  const [otherSessions, setOtherSessions] = useState<Session[] | null>(null)
  const [created, setCreated] = useState<UserProfile | null>(null)
  const signedOut = useRef(onSignedOut)
  signedOut.current = onSignedOut
  const activeTab = tab === "Администрирование" && profile?.role !== "Admin" ? "Профиль" : tab
  const profileId = profile?.id

  useEffect(() => {
    setSessions(null)
    setSelectedUser(null)
    setOtherSessions(null)
    setCreated(null)
    setNotice(null)
    setConfirmation(null)
  }, [profileId])

  useEffect(() => {
    if (activeTab !== "Сессии" || !profileId) return

    let active = true
    setOwnLoading(true)

    identityApi.sessions().then((items) => {
      if (active) setSessions(items)
    }).catch((error: unknown) => {
      if (!active) return
      if (error instanceof ApiProblem && error.status === 401) {
        signedOut.current()
        return
      }

      setSessions(null)
      setNotice({ error: true, text: message(error) })
    }).finally(() => {
      if (active) setOwnLoading(false)
    })

    return () => { active = false }
  }, [activeTab, profileId, revision])

  async function run(action: () => Promise<void>) {
    if (busyRef.current) return

    busyRef.current = true
    setBusy(true)
    setNotice(null)

    try {
      await action()
    } catch (error: unknown) {
      if (error instanceof ApiProblem && error.status === 401) {
        onSignedOut()
        return
      }
      setNotice({ error: true, text: message(error) })
    } finally {
      busyRef.current = false
      setBusy(false)
    }
  }

  function success(text: string) {
    setNotice({ error: false, text })
  }

  function reload() {
    setSessions(null)
    setRevision((value) => value + 1)
  }

  function selectTab(next: Tab) {
    setNotice(null)
    setTab(next)
  }

  function signOut(mode: "current" | "other" | "all") {
    const other = mode === "other"
    setConfirmation({
      title: mode === "current" ? "Выйти из аккаунта" : other ? "Завершить другие сессии" : "Завершить все сессии",
      detail: other ? "Текущий вход сохранится. Остальные устройства потеряют доступ." : "Для продолжения потребуется снова войти.",
      action: async () => {
        if (mode === "current") await identityApi.logout()
        else if (other) await identityApi.logoutOtherSessions()
        else await identityApi.logoutAll()

        if (other) {
          reload()
          success("Остальные сессии завершены.")
        } else {
          onSignedOut()
        }
      },
    })
  }

  function revokeOwn(session: Session) {
    setConfirmation({
      title: session.isCurrent ? "Завершить текущую сессию" : "Завершить сессию",
      detail: session.isCurrent ? "Вы будете отключены от аккаунта." : "Это устройство потеряет доступ к аккаунту.",
      action: async () => {
        await identityApi.revokeSession(session.sessionId)

        if (session.isCurrent) onSignedOut()
        else {
          reload()
          success("Сессия завершена.")
        }
      },
    })
  }

  function changePassword(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const currentPassword = text(data, "currentPassword")
    const newPassword = text(data, "newPassword")

    if (newPassword !== text(data, "confirmPassword")) {
      setNotice({ error: true, text: "Новый пароль и подтверждение не совпадают." })
      form.querySelector<HTMLInputElement>('input[name="confirmPassword"]')?.focus()
      return
    }

    void run(async () => {
      await identityApi.changePassword(currentPassword, newPassword)
      form.reset()
      onSignedOut()
    })
  }

  function createUser(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const role = text(data, "role")

    if (role !== "Admin" && role !== "User") {
      setNotice({ error: true, text: "Выберите роль пользователя." })
      return
    }

    const input: UserAccountInput = {
      firstName: text(data, "firstName").trim(),
      lastName: text(data, "lastName").trim(),
      patronymic: text(data, "patronymic").trim() || null,
      username: text(data, "username").trim(),
      email: text(data, "email").trim(),
      password: text(data, "password"),
    }

    void run(async () => {
      setCreated(null)
      setCreated(await identityApi.createUser(input, role as UserRole))
      form.reset()
      success("Учётная запись создана.")
    })
  }

  function lookupUser(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const userId = text(new FormData(event.currentTarget), "userId").trim()
    const valid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

    setSelectedUser(null)
    setOtherSessions(null)

    if (!valid.test(userId) || userId === "00000000-0000-0000-0000-000000000000") {
      setNotice({ error: true, text: "Введите действительный UUID пользователя." })
      return
    }

    if (userId.toLowerCase() === profile?.id.toLowerCase()) {
      setNotice({ error: true, text: "Собственные сессии доступны в разделе «Сессии»." })
      return
    }

    void run(async () => {
      const result = await identityApi.userSessions(userId)
      setSelectedUser(userId)
      setOtherSessions(result)
    })
  }

  function revokeOther(session?: Session) {
    const userId = selectedUser
    if (!userId) return

    setConfirmation({
      title: session ? "Завершить сессию пользователя" : "Завершить все сессии пользователя",
      detail: "Пользователь потеряет доступ с выбранных устройств.",
      action: async () => {
        if (session) {
          await identityApi.revokeUserSession(userId, session.sessionId)
          setOtherSessions((items) => items?.filter((item) => item.sessionId !== session.sessionId) ?? null)
        } else {
          await identityApi.revokeUserSessions(userId)
          setOtherSessions([])
        }

        success(session ? "Сессия пользователя завершена." : "Все сессии пользователя завершены.")
      },
    })
  }

  if (loading) {
    return <section className="account account-state" aria-busy="true">
      <span className="account-eyebrow">Учётная запись</span>
      <h1 id="heading" tabIndex={-1}>Загрузка<span>.</span></h1>
      <p>Получаем данные профиля.</p>
    </section>
  }

  if (!profile) {
    return <section className="account account-state">
      <span className="account-eyebrow">Учётная запись</span>
      <h1 id="heading" tabIndex={-1}>Войдите в аккаунт<span>.</span></h1>
      <p>Для управления профилем необходима активная сессия.</p>
      <a className="primary" href="#/login">Войти <span aria-hidden="true">→</span></a>
    </section>
  }

  const tabs: Tab[] = profile.role === "Admin"
    ? ["Профиль", "Сессии", "Безопасность", "Администрирование"]
    : ["Профиль", "Сессии", "Безопасность"]

  return (
    <section className="account" aria-labelledby="heading" aria-busy={busy}>
      <div className="account-heading">
        <div>
          <span className="account-eyebrow">Настройки</span>
          <h1 id="heading" tabIndex={-1}>Мой аккаунт<span>.</span></h1>
          <p>Профиль, устройства и управление доступом.</p>
        </div>
        <div className="account-identity">
          <div className="account-avatar" aria-hidden="true">{profile.email.slice(0, 1).toUpperCase()}</div>
          <div>
            <strong>{profile.email}</strong>
            <span>{profile.role === "Admin" ? "Администратор" : "Пользователь"}</span>
          </div>
        </div>
      </div>

      <div className="account-layout">
        <nav className="account-nav" aria-label="Разделы аккаунта">
          {tabs.map((item, index) => (
            <button type="button" className={activeTab === item ? "active" : ""}
              aria-current={activeTab === item ? "page" : undefined} disabled={busy} key={item} onClick={() => selectTab(item)}>
              <span className="account-nav-number">0{index + 1}</span><span>{item}</span>
              <span className="account-arrow" aria-hidden="true">→</span>
            </button>
          ))}
          <button type="button" className="account-nav-logout" disabled={busy} onClick={() => signOut("current")}>
            <span className="account-nav-number">↗</span><span>Выйти</span>
          </button>
        </nav>

        <div className="account-content">
          {notice && <div className={"account-notice " + (notice.error ? "error" : "success")}
              role={notice.error ? "alert" : "status"}>
            <b>{notice.error ? "Не удалось выполнить действие" : "Готово"}</b><p>{notice.text}</p>
          </div>}
          {busy && <p className="account-progress" role="status">Выполняем запрос…</p>}

          {activeTab === "Профиль" && <div className="account-stack">
            <SectionTitle number="01" title="Профиль" description="Основные сведения вашей учётной записи." />
            <div className="account-card">
              <dl className="account-profile-details">
                <div><dt>Электронная почта</dt><dd>{profile.email}</dd></div>
                <div><dt>Роль</dt><dd><span className="account-tag"><i />{profile.role === "Admin" ? "Администратор" : "Пользователь"}</span></dd></div>
                <div><dt>Идентификатор пользователя</dt><dd className="account-mono">{profile.id}</dd></div>
              </dl>
            </div>
            <div className="account-card account-quick">
              <div><h3>Контроль доступа</h3><p>Следите за активными сессиями и завершайте подключения к аккаунту.</p></div>
              <button className="account-outline" type="button" onClick={() => selectTab("Сессии")}>
                Мои сессии <span aria-hidden="true">→</span>
              </button>
            </div>
          </div>}

          {activeTab === "Сессии" && <div className="account-stack">
            <SectionTitle number="02" title="Мои сессии" description="Устройства с доступом к аккаунту. Время указано по вашему часовому поясу." />
            <div className="account-toolbar">
              <span>{sessions === null ? "Активные сессии" : "Активных сессий: " + sessions.length}</span>
              <button className="account-outline" type="button" disabled={busy || ownLoading} onClick={reload}>Обновить</button>
            </div>
            {ownLoading ? <p className="account-empty" role="status">Загружаем сессии…</p>
              : sessions !== null ? <SessionList sessions={sessions} busy={busy} onRevoke={revokeOwn} />
                : <p className="account-empty">Обновите список сессий.</p>}
            <div className="account-card account-danger">
              <h3>Управление сессиями</h3>
              <p>Если устройство потеряно или вы не узнаёте подключение, завершите соответствующие сессии.</p>
              <div className="account-button-row">
                <button className="account-outline" type="button" disabled={busy} onClick={() => signOut("other")}>Завершить остальные</button>
                <button className="account-outline danger" type="button" disabled={busy} onClick={() => signOut("all")}>Завершить все</button>
              </div>
            </div>
          </div>}

          {activeTab === "Безопасность" && <div className="account-stack">
            <SectionTitle number="03" title="Безопасность" description="Измените пароль, чтобы защитить доступ к аккаунту." />
            <form className="account-card account-form" onSubmit={changePassword}>
              <h3>Изменить пароль</h3>
              <fieldset disabled={busy}>
                <Field label="Текущий пароль" name="currentPassword" type="password" max={128} autoComplete="current-password" />
                <Field label="Новый пароль" name="newPassword" type="password" min={12} max={128} autoComplete="new-password" />
                <Field label="Повторите новый пароль" name="confirmPassword" type="password" min={12} max={128} autoComplete="new-password" />
                <p className="account-help">От 12 до 128 символов. После изменения пароля все активные сессии будут завершены.</p>
                <button className="primary" type="submit">Изменить пароль <span aria-hidden="true">→</span></button>
              </fieldset>
            </form>
          </div>}

          {activeTab === "Администрирование" && profile.role === "Admin" && <div className="account-stack">
            <SectionTitle number="04" title="Администрирование" description="Создание учётных записей и управление сессиями других пользователей." />
            <form className="account-card account-form admin-create" onSubmit={createUser}>
              <h3>Создать пользователя</h3><p>Укажите данные пользователя и назначьте соответствующую роль.</p>
              <fieldset disabled={busy}>
                <div className="account-form-grid">
                  <Field label="Имя" name="firstName" max={100} />
                  <Field label="Фамилия" name="lastName" max={100} />
                  <Field label="Отчество" name="patronymic" required={false} max={100} />
                  <Field label="Имя пользователя" name="username" min={3} max={50} placeholder="user_01" />
                  <Field label="Электронная почта" name="email" type="email" max={320} placeholder="name@example.org" />
                  <Field label="Пароль" name="password" type="password" min={12} max={128} autoComplete="new-password" />
                  <label className="account-field"><span>Роль</span>
                    <select name="role" defaultValue="User"><option value="User">Пользователь</option><option value="Admin">Администратор</option></select>
                  </label>
                </div>
                <p className="account-help">Обычному пользователю нужно подтвердить почту перед входом. Администратор может войти сразу.</p>
                <button className="primary" type="submit">Создать пользователя <span aria-hidden="true">→</span></button>
              </fieldset>
              {created && <div className="account-created"><b>Новая учётная запись</b><p>{created.email}</p><span className="account-mono">{created.id}</span></div>}
            </form>
            <div className="account-card admin-sessions">
              <h3>Сессии пользователя</h3><p>Введите идентификатор пользователя, чтобы просмотреть его активные сессии.</p>
              <form className="account-user-search" onSubmit={lookupUser}>
                <Field label="Идентификатор пользователя (UUID)" name="userId" max={36} placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" />
                <button className="primary" type="submit" disabled={busy}>Найти <span aria-hidden="true">→</span></button>
              </form>
              {selectedUser && otherSessions !== null && <div className="account-user-result">
                <div className="account-toolbar">
                  <span className="account-mono">{selectedUser}</span>
                  <button className="account-outline danger" type="button" disabled={busy || !otherSessions.length} onClick={() => revokeOther()}>Завершить все</button>
                </div>
                <SessionList sessions={otherSessions} busy={busy} onRevoke={revokeOther} />
              </div>}
            </div>
          </div>}
        </div>
      </div>

      {confirmation && <ConfirmDialog confirmation={confirmation} cancel={() => setConfirmation(null)}
        confirm={() => {
          const action = confirmation.action
          setConfirmation(null)
          void run(action)
        }} />}
    </section>
  )
}
