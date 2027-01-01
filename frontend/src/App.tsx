import { lazy, Suspense, useEffect, useRef, useState, type FormEvent, type PointerEvent } from "react"
import { gsap } from "gsap"
import { ScrollToPlugin } from "gsap/ScrollToPlugin"
import { allFields, emailField, nameField, markerLines, outputValues, passage, progress, records, settled } from "./records"
import type { Pose } from "./Installation"
import { identityApi, ApiProblem, type UserProfile, type UserAccountInput } from "./identity-api"
import { resolveRoute, visualRoute } from "./routes"
import NotFound from "./NotFound"
import Account from "./Account"
import "./anonymization.css"

const Anonymization = lazy(() => import("./Anonymization"))

gsap.registerPlugin(ScrollToPlugin)
const prefersStill = matchMedia("(prefers-reduced-motion: reduce)")
const length = records.length
const ease = (t: number) => t === 1 ? 1 :
  1 - Math.exp(-7.8*t)*(Math.cos(5.3*t)+1.47*Math.sin(5.3*t))

const paths = {
  expand: "M9 4H4v5m11-5h5v5M9 20H4v-5m11 5h5v-5",
  collapse: "M4 9h5V4m11 5h-5V4M4 15h5v5m11-5h-5v5",
  arrow: "M4 12h16m-6-6 6 6-6 6",
  back: "M20 12H4m6-6-6 6 6 6",
  prev: "m14.5 6-6 6 6 6",
  next: "m9.5 6 6 6-6 6",
  check: "m4.5 12 5 5 10-10",
  again: "M4 10a8.3 8.3 0 1 1 2.2 8M4 4v6h6",
  show: "M2 12Q12 -3 22 12Q12 27 2 12ZM15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0",
  hide: "m3 3 18 18M9 5.4Q16 3 22 12l-3.1 3.6M5.2 7.9 2 12Q9 22 16.3 18M10 10a3 3 0 0 0 4 4",
  play: "M6 4.8Q6 3.2 7.5 4l12 7q1.6 1 0 2l-12 7Q6 21 6 19.2Z",
  pause: "M6 5h4v14H6zm8 0h4v14h-4z",
  filter: "M3 9v6M9 4v16M15 4v16M21 9v6",
  save: "M12 3v12m-5-5 5 5 5-5M4 16v4h16v-4",
}

function Icon({name, size=20}: {name: keyof typeof paths, size?:number}) {
  const filled = name==="play" || name==="pause"
  return <svg width={size} height={size} viewBox="0 0 24 24" fill={filled?"currentColor":"none"}
    stroke="currentColor" strokeWidth={filled?0:1.75} strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
    <path d={paths[name]}/>
  </svg>
}

function Brand() {
  return <span className="brand">
    <svg width="40" height="36" viewBox="0 0 40 36" aria-hidden="true" fill="currentColor">
      <path d="M.8 33 15.4 3h7.2L8 33zm11.4 0 12.5-25.7 3.65 7.55L19.5 33zM23.7 33l6.75-13.9L37.2 33z"/>
    </svg>
    Anonymizer
  </span>
}


function route() { return resolveRoute(location.pathname, location.hash) }

type AuthMode = "login" | "register" | "setup" | "forgot-password" | "request-confirmation"

const fields = {
    firstName: { label: "Имя", max: 100 },
    lastName: { label: "Фамилия", max: 100 },
    patronymic: { label: "Отчество", max: 100 },
    username: { label: "Имя пользователя", max: 50 },
    email: { label: "Электронная почта", max: 320 },
    password: { label: "Пароль", max: 128 },
    setupSecret: { label: "Секрет первичной настройки", max: 512 }
}

type Field = keyof typeof fields

function validation(input: HTMLInputElement, creating: boolean): string {
    const value = input.value.trim()
    const key = input.id as Field

    if (!value) {
        if (key === "patronymic") {
            return ""
        }

        return "Заполните поле «" + fields[key].label + "»."
    }

    if (key === "email" && input.validity.typeMismatch) {
        return "Проверьте адрес, например name@example.org."
    }

    if (key === "username" && !/^[a-zA-Z0-9._-]{3,50}$/.test(value)) {
        return "От 3 до 50 символов. Допустимы латинские буквы, цифры и знаки . _ -"
    }

    if (["firstName", "lastName", "patronymic"].includes(key) && !/^[\p{L} '-]+$/u.test(value)) {
        return "Допустимы буквы, пробелы, апостроф и дефис."
    }

    if (key === "password" && creating && input.value.length < 12) {
        return "Введите не менее 12 символов."
    }

    return ""
}

function Auth({mode, onSignedIn}: {mode: AuthMode, onSignedIn: (profile: UserProfile) => void}) {
    const [shown, show] = useState(false)
    const [message, setMessage] = useState("")
    const [success, setSuccess] = useState(false)
    const [pending, setPending] = useState(false)
    const [errors, setErrors] = useState<Partial<Record<Field, string>>>({})
    const [setupRequired, setSetupRequired] = useState(false)

    const setup = mode === "setup"
    const register = mode === "register"
    const creating = setup || register
    const request = mode === "forgot-password" || mode === "request-confirmation"
    const claims = {
        login: {heading: "Вход", button: "Войти"},
        register: {heading: "Регистрация", button: "Зарегистрироваться"},
        setup: {heading: "Первичная настройка", button: "Создать администратора"},
        "forgot-password": {heading: "Восстановление пароля", button: "Отправить ссылку"},
        "request-confirmation": {heading: "Подтверждение почты", button: "Отправить письмо"}
    }[mode]

    async function submit(event: FormEvent<HTMLFormElement>) {
        event.preventDefault()

        if (pending) {
            return
        }

        const form = event.currentTarget
        const problems: Partial<Record<Field, string>> = {}
        let first: HTMLInputElement | undefined

        for (const input of form.querySelectorAll("input")) {
            const problem = validation(input, creating)

            if (problem) {
                problems[input.id as Field] = problem
                first ??= input
            }
        }

        setErrors(problems)
        setMessage("")
        setSuccess(false)
        setSetupRequired(false)

        if (first) {
            first.focus()
            return
        }

        const data = (id: Field) => form.querySelector<HTMLInputElement>("#" + id)?.value ?? ""
        setPending(true)

        try {
            if (mode === "login") {
                const profile = await identityApi.login(data("email").trim(), data("password"))
                form.reset()
                onSignedIn(profile)
                return
            }

            if (request) {
                if (mode === "forgot-password") {
                    await identityApi.requestPasswordReset(data("email").trim())
                } else {
                    await identityApi.requestEmailConfirmation(data("email").trim())
                }

                setMessage("Если запрос допустим, письмо будет отправлено на указанный адрес.")
            } else {
                const input: UserAccountInput = {
                    email: data("email").trim(),
                    username: data("username").trim(),
                    password: data("password"),
                    firstName: data("firstName").trim(),
                    lastName: data("lastName").trim(),
                    patronymic: data("patronymic").trim() || null
                }

                if (setup) {
                    await identityApi.setup(input, data("setupSecret"))
                    setMessage("Первый администратор создан. Теперь можно войти в систему.")
                } else {
                    await identityApi.register(input)
                    setMessage("Учётная запись создана. Подтвердите адрес электронной почты перед входом.")
                }
            }

            form.reset()
            show(false)
            setSuccess(true)
        } catch (error) {
            if (error instanceof ApiProblem) {
                const mapped: Partial<Record<Field, string>> = {}

                for (const [serverField, messages] of Object.entries(error.errors)) {
                    const local = (Object.keys(fields) as Field[]).find(key => key.toLowerCase() === serverField.toLowerCase())

                    if (local && messages.length) {
                        mapped[local] = messages[0]
                    }
                }

                setErrors(mapped)
                setSetupRequired(error.code === "identity.setup_required")
                setMessage(error.message)

                if (error.code === "identity.setup_already_completed") {
                    setMessage("Первичная настройка уже завершена. Войдите в систему.")
                }
            } else {
                setMessage("Не удалось выполнить запрос. Проверьте подключение и повторите попытку.")
            }
        } finally {
            setPending(false)
        }
    }

    function field(key: Field) {
        const password = key === "password"
        const secret = key === "setupSecret"
        const error = errors[key]
        const help = password && creating && !error
        const type = (password && !shown) || secret ? "password" : key === "email" ? "email" : "text"
        const autoComplete = secret ? "off" : password ? creating ? "new-password" : "current-password" : key === "email" ? "email" : key === "username" ? "username" : "off"

        return <div className={"field field-" + key}>
            <label htmlFor={key}>
                {fields[key].label}
                {key === "patronymic" && <span> (необязательно)</span>}
            </label>
            <div className="input-wrap">
                <input id={key} type={type}
                    autoComplete={autoComplete} maxLength={fields[key].max} required={key !== "patronymic"}
                    disabled={pending} spellCheck={false}
                    autoCapitalize={key === "username" || key === "email" || password || secret ? "none" : "words"}
                    placeholder={key === "email" ? "name@example.org" : key === "username" ? "user_01" : undefined}
                    aria-invalid={!!error} aria-describedby={error || help ? key + "-hint" : undefined}
                    onChange={event => {
                        setMessage("")
                        setSuccess(false)
                        if (error) {
                            setErrors({...errors, [key]: validation(event.target, creating)})
                        }
                    }}/>
                {password && <button type="button" disabled={pending} onClick={() => show(!shown)} aria-label={shown ? "Скрыть пароль" : "Показать пароль"}>
                    <Icon name={shown ? "hide" : "show"}/>
                </button>}
            </div>
            {(error || help) && <small className={error ? "error" : ""} id={key + "-hint"}>{error || "От 12 до 128 символов"}</small>}
        </div>
    }

    return <form className={creating ? "auth register" : "auth"} aria-labelledby="heading"
        aria-describedby="hint" aria-busy={pending} onSubmit={submit} noValidate>
        <h1 id="heading" tabIndex={-1}>{claims.heading}<span>.</span></h1>
        {mode === "login" && <p className="alternate">Нет учётной записи? <a href="#/register">Зарегистрироваться</a></p>}
        {register && <p className="alternate">Есть учётная запись? <a href="#/login">Войти</a></p>}
        {setup && <p className="alternate">Создайте первую учётную запись администратора.</p>}
        {request && <p className="alternate">Укажите адрес электронной почты вашей учётной записи.</p>}
        {creating && <>
            <div className="pair">{field("firstName")}{field("lastName")}</div>
            {field("patronymic")}
            {field("username")}
        </>}
        {field("email")}
        {!request && field("password")}
        {setup && field("setupSecret")}

        {mode === "login" && <div className="auth-links"><a href="#/forgot-password">Забыли пароль?</a><a href="#/request-confirmation">Подтвердить почту</a></div>}
        <button className="primary" type="submit" disabled={pending || success && creating}>{pending ? "Подождите…" : claims.button}<Icon name="arrow"/></button>
        <p id="hint" className={success ? "auth-success" : message ? "auth-error" : ""} role="status">{message}</p>
        {setupRequired && <p className="alternate"><a href="#/setup">Первичная настройка</a></p>}
        {(setup || request || success && register) && <p className="alternate"><a href="#/login">Перейти ко входу</a></p>}
        {mode === "login" && <p className="auth-setup-link"><a href="#/setup">Первичная настройка системы</a></p>}
    </form>
}

function Column({label, checked, onChange, locked}:{
  label:string
  checked:boolean
  onChange:()=>void
  locked:boolean
}) {
  return <th scope="col">
    <label className="column">
      <input type="checkbox" checked={checked} disabled={locked} onChange={onChange}/>
      <span className="box"><Icon name="check" size={15}/></span>
      {label}
    </label>
  </th>
}

function Marker({value}: {value: string}) {
  const [type, identifier] = markerLines(value)
  return <span className="token"><span>{type}</span><wbr/><span>{identifier}</span></span>
}

// В файл попадают только шесть вымышленных строк с экрана.
function saveExample(selection:number) {
  const lines=records.map((item,i)=>[item.id,...outputValues(i,selection)].join(";"))
  const blob=new Blob(["\uFEFF№;Имя;Электронная почта\r\n"+lines.join("\r\n")],{type:"text/csv;charset=utf-8"})
  const link=document.createElement("a")
  link.href=URL.createObjectURL(blob)
  link.download="пример.csv"
  link.click()
  setTimeout(()=>URL.revokeObjectURL(link.href),1000)
}

function useInstallation() {
  const canvas=useRef<HTMLCanvasElement>(null)
  const pose=useRef<Pose>({
    flow:"loop",position:.22,fields:allFields,detail:0,focus:0,yaw:0,pitch:0,view:visualRoute(route()) ?? "login",assembly:1,scroll:0,
  })
  const drag=useRef<{id:number,x:number,y:number} | null>(null)
  const target=useRef({yaw:0,pitch:0})
  const [still,setStill]=useState(prefersStill.matches)
  const [poster,setPoster]=useState(true)
  const [running,setRunning]=useState(!prefersStill.matches)
  const [reading,report]=useState(()=>progress(pose.current))
  const [page,setPage]=useState(route)
  const visual = visualRoute(page) !== null
  const [selection,setSelection]=useState(allFields)
  const [detail,setDetail]=useState(false)
  const [focused,setFocused]=useState(false)
  const [done,setDone]=useState(false)
  const [speed,setSpeed]=useState(1)
  const dirty=useRef(true)
  const marker=useRef<HTMLElement>(null)
  const last=useRef(reading)
  const holder=useRef<HTMLDivElement>(null)

  function update() {
    dirty.current=true
    const next=progress(pose.current)
    if (marker.current) {
      const t=passage(pose.current,next.row)
      marker.current.classList.toggle("converted",t>=.5)
      marker.current.style.left=(t*100)+"%"
      marker.current.style.opacity=String(Math.min(1,Math.abs(.5-t)*7,t*10,(1-t)*10))
    }
    if (last.current.row!==next.row || last.current.count!==next.count || last.current.changed!==next.changed) {
      last.current=next
      report(next)
    }
  }

  function goTo(position:number, mode:boolean, play:boolean) {
    const state=pose.current
    state.flow=mode?"detail":"loop"
    state.position=position
    setDetail(mode)
    setDone(mode && position===length)
    setRunning(play)
    update()
  }

  function toggleField(mask:number) {
    const next=selection ^ mask
    pose.current.fields=next
    setSelection(next)
    if (!next) setRunning(false)
    if (!selection && next && !still) setRunning(true)
    update()
  }

  function step(offset:number) {
    const row=(reading.row+offset+length)%length
    goTo(detail && row===length-1?length:row+settled,detail,false)
  }

  function start() {
    setFocused(false)
    goTo(still ? settled : 0,true,!still)
    if (holder.current && holder.current.getBoundingClientRect().top<0) {
      gsap.to(window,{scrollTo:{y:0,autoKill:true},duration:still?0:.45,ease,overwrite:true})
    }
  }

  function control() {
    if (!detail || done) return start()
    if (still) {
      const row=reading.row+1
      goTo(row===length-1?length:Math.min(length,row+settled),true,false)
      return
    }
    setRunning(!running)
  }

  function reset() {
    setFocused(false)
    goTo(.22,false,!still)
  }

  useEffect(()=>{
    function navigate() {
      const next=route()
      setPage(next)
      setFocused(false)
      if (next!=="home" && pose.current.flow==="detail") setRunning(false)
      window.scrollTo(0,0)
      requestAnimationFrame(()=>document.querySelector<HTMLElement>("#heading")?.focus({preventScroll:true}))
    }
    function motion() {
      setStill(prefersStill.matches)
      if (prefersStill.matches) {
        setRunning(false)
        if (pose.current.flow==="detail" && pose.current.position<length) {
          const row=Math.floor(pose.current.position)
          goTo(row===length-1?length:row+settled,true,false)
        }
      }
    }
    window.addEventListener("hashchange",navigate)
    prefersStill.addEventListener("change",motion)
    return ()=>{
      window.removeEventListener("hashchange",navigate)
      prefersStill.removeEventListener("change",motion)
    }
  },[])

  useEffect(()=>{
    let alive = true
    let dispose=()=>{}
    const current = canvas.current
    if (!current) return
    const el: HTMLCanvasElement = current
    setPoster(true)

    async function init() {
      const ctx=el.getContext("webgl2",{alpha:true,antialias:false})
      if(!ctx) return
      const [{createInstallation}]=await Promise.all([
        import("./Installation"),
        document.fonts.load('600 18px Onest','Иван М.'),
        document.fonts.load('500 16px Mono','anna@example.org 01'),
      ])
      if (!alive) return
      const model=createInstallation(el,ctx)
      let ready=false
      const resize=()=>{
        model.resize(el.clientWidth,el.clientHeight)
        dirty.current=true
      }
      const render=()=>{
        if (!dirty.current || document.hidden || !el.clientWidth || ctx.isContextLost()) return
        model.draw(pose.current)
        dirty.current=false
        if (!ready) {
          ready=true
          setPoster(false)
        }
      }
      const lost=(e:Event)=>{
        e.preventDefault()
        ready=false
        setPoster(true)
      }
      const observer=new ResizeObserver(resize)
      observer.observe(el)
      el.addEventListener("webglcontextlost",lost)
      el.addEventListener("webglcontextrestored",resize)
      resize()
      render()
      gsap.ticker.add(render)
      dispose=()=>{
        gsap.ticker.remove(render)
        observer.disconnect()
        el.removeEventListener("webglcontextlost",lost)
        el.removeEventListener("webglcontextrestored",resize)
        model.dispose()
      }
    }
    init().catch(()=>{if(alive)setPoster(true)})
    return ()=>{
      alive=false
      dispose()
    }
  },[visual])

  useEffect(()=>{
    const state=pose.current
    const work=page==="home"
    state.view=visualRoute(page) ?? "login"
    document.title=({home:"Обезличивание данных",login:"Вход",register:"Регистрация",setup:"Первичная настройка",account:"Мой аккаунт",anonymization:"Обезличивание","forgot-password":"Восстановление пароля","request-confirmation":"Подтверждение почты","not-found":"Страница не найдена"})[page]+" — Anonymizer"
    update()
    const context=gsap.context(()=>{
      if (!work) {
        gsap.fromTo(state,{assembly:0},{
          assembly:1, duration:still?0:1.05, ease:"power3.out",
          onUpdate:()=>{dirty.current=true},
        })
      }
      gsap.to(state,{
        focus:focused ? 1 : 0,
        detail:work && detail && !done ? 1:0,
        duration:still?0:.72,ease,onUpdate:()=>{dirty.current=true},
      })
    },holder)
    return ()=>{context.kill()}
  },[page,detail,done,still,focused])

  useEffect(()=>{
    const state=pose.current
    drag.current=null
    target.current.yaw=target.current.pitch=0
    if(still) {
      state.yaw=state.pitch=state.scroll=0
      dirty.current=true
    }

    // Одна шкала времени для всех слоёв. Скрытая вкладка не накапливает шаги.
    function advance(_clock:number,ms:number) {
      if(document.hidden) return
      const dt=Math.min(.075,ms*.001)
      if (running && page==="home" && !still) {
        if (state.flow==="loop") {
          state.position=(state.position+dt/2.75)%length
        } else {
          state.position=Math.min(length,state.position+dt*speed/3.3)
          if (state.position>=length) {
            setRunning(false)
            setDone(true)
          }
        }
        update()
      }

      // Меняется только целевой ракурс. Количество событий указателя не влияет на скорость камеры.
      for (const axis of ["yaw","pitch"] as const) {
        const d=target.current[axis]-state[axis]
        if (!d) continue
        state[axis]+=Math.abs(d)<.00015 ? d : d*(1-Math.exp(-dt*(drag.current?17:8)))
        dirty.current=true
      }
    }

    function scroll() {
      if (still || page!=="home") return
      state.scroll=Math.min(1,Math.max(0,scrollY/200))
      dirty.current=true
    }

    gsap.ticker.add(advance,false,true)
    window.addEventListener("scroll",scroll,{passive:true})
    return ()=>{
      gsap.ticker.remove(advance)
      window.removeEventListener("scroll",scroll)
    }
  },[page,running,still,speed])

  function down(event:PointerEvent<HTMLCanvasElement>) {
    if (still || poster || !event.isPrimary || event.button!==0) return
    const el=event.currentTarget
    el.setPointerCapture(event.pointerId)
    drag.current={id:event.pointerId,x:event.clientX,y:event.clientY}
  }

  function move(event:PointerEvent<HTMLCanvasElement>) {
    const point=drag.current
    if (!point || event.pointerId!==point.id) return
    const el=event.currentTarget
    target.current.yaw=gsap.utils.clamp(-.32,.23,(point.x-event.clientX)*1.12/el.clientWidth)
    target.current.pitch=gsap.utils.clamp(-.11,.105,(event.clientY-point.y)*.63/el.clientHeight)
  }

  function up(event:PointerEvent<HTMLCanvasElement>) {
    if (event.pointerId!==drag.current?.id) return
    drag.current=null
    target.current.yaw=target.current.pitch=0
  }

  const model=<div className={focused?"model focused":"model"} aria-hidden={page!=="home"}>
    <canvas ref={canvas} role="img" aria-label="Слева исходная таблица. Справа те же строки, в выбранных столбцах данные заменены маркерами."
      className={still || poster?"fixed":""}
      onPointerDown={down} onPointerMove={move} onLostPointerCapture={up}
      onPointerUp={up} onPointerCancel={up}/>
    {poster && page==="home" && <img className="poster" src="/installation.webp" alt="" fetchPriority="high"/>}
    {poster && page!=="home" && <div className="auth-placeholder"><Brand/></div>}
    {page==="home" && !poster && <button className="focus-result" aria-pressed={focused}
      onClick={()=>setFocused(!focused)}>
      <Icon name={focused?"collapse":"expand"} size={16}/>
      {focused?"Вся сцена":"Увеличить выходную таблицу"}
    </button>}
  </div>

  return {
    holder, marker, page, detail, running, setRunning, done, control, model, speed, setSpeed,
    toggleField, selection, reading, reset, step, still,
  }
}

type Workspace = ReturnType<typeof useInstallation>

function Preview({workspace:w}:{workspace:Workspace}) {
  const {detail,done,reading,selection,running,still}=w
  const {row,count}=reading
  const hint = selection ? "Выберите столбцы для замены значений маркерами." : "Отметьте хотя бы один столбец для обработки."
  const title = done ? "Результат примера" : "Обезличивание"
  const repeat = done && still
  let label = "Запустить пример"
  let symbol:keyof typeof paths = "play"
  if (done) {
    label=repeat?"Сначала":"Повторить"
    symbol="again"
  } else if (detail) {
    if (still) {
      label="Дальше"
      symbol="arrow"
    } else {
      label=running?"Пауза":"Продолжить"
      symbol=running?"pause":"play"
    }
  }

  return <section className="work" aria-labelledby="heading">
    <h1 id="heading" tabIndex={-1}>{title}<span>.</span></h1>
    <p className="hint" role="status">
      {done?"В строках 01 и 05 совпадают маркеры.":detail?
        "Обработано "+count+" из "+length+" строк. "+(selection===allFields?"Заменяем имя и почту.":selection===emailField?"Заменяем почту.":"Заменяем имя."):hint}
    </p>
    <div className="home-entry">
        <a className="primary" href="#/anonymization">Обработать свой документ<Icon name="arrow"/></a>
    </div>
    <div className={detail?"sheet processing":"sheet"}>
      <table aria-label="Шесть вымышленных записей">
        <thead><tr>
          <th scope="col">№</th>
          <Column label="Имя" checked={!!(selection&nameField)} locked={detail} onChange={()=>w.toggleField(nameField)}/>
          <Column label="Электронная почта" checked={!!(selection&emailField)} locked={detail} onChange={()=>w.toggleField(emailField)}/>
        </tr></thead>
        <tbody>
          {records.map((item,i)=>{
            const active=i===row && !done && !!selection
            const values=outputValues(i,selection)
            const after=i<count
            return <tr key={item.id} className={active?"active":""}>
              <th scope="row">{item.id}</th>
              <td className={after && (selection&nameField)?"masked":""}>{after && (selection&nameField)?<Marker value={values[0]}/>:item.name}</td>
              <td className={after && (selection&emailField)?"masked":""}>{after && (selection&emailField)?<Marker value={values[1]}/>:item.email}</td>
            </tr>
          })}
        </tbody>
      </table>
    </div>
    <div className="actions">
      <button className="anon-outline" disabled={!selection} onClick={w.control}>
        <Icon name={symbol}/>{label}
      </button>
      {detail && <button className="reset" onClick={w.reset}>К настройкам</button>}
      {done && <button className="export" onClick={()=>saveExample(selection)} aria-label="Скачать пример в CSV" title="Скачать пример в CSV"><Icon name="save" size={18}/><span>CSV</span></button>}
      {detail && !done && !still && <button className="speed" onClick={()=>w.setSpeed(w.speed===1 ? .5 : w.speed===.5 ? 2 : 1)}
        aria-label={"Скорость показа "+w.speed+". Изменить скорость"}>{String(w.speed).replace(".",",")}×</button>}
      <span className="sample">Пример данных</span>
    </div>
  </section>
}

function Monitor({workspace:w}:{workspace:Workspace}) {
  const {detail,still,running,done,reading,selection}=w
  const row=records[reading.row]
  const [name,email]=outputValues(reading.row,selection)
  const waiting=detail && !reading.changed
  return <footer>
    <div className="transport">
      <div className="buttons">
        <button aria-label="Предыдущая строка" disabled={!selection} onClick={()=>w.step(-1)}><Icon name="prev" size={18}/></button>
        {!still && <button className="pause" disabled={!selection} aria-label={running?"Приостановить поток":"Запустить поток"}
          title={running?"Приостановить поток":"Запустить поток"}
          onClick={()=>done?w.control():w.setRunning(!running)}><Icon name={running?"pause":"play"} size={17}/></button>}
        <button aria-label="Следующая строка" disabled={!selection} onClick={()=>w.step(1)}><Icon name="next" size={18}/></button>
      </div>
      <span className="index">Строка <b>{row.id}</b><span> / 06</span></span>
    </div>
    <div className="comparison">
      <div className="before">
        <span>Исходные данные</span>
        <div><b>{row.name}</b> <span>{row.email}</span></div>
      </div>
      <div className="channel" aria-hidden="true">
        <Icon name="filter" size={23}/>
        <span/>
        {!still && !!selection && !done && <i ref={w.marker} className="signal"/>}
      </div>
      <div className={"after"+(waiting?" waiting":"")}>
        <span>{waiting?"Обрабатывается":"На выходе"}</span>
        <div>
          <b className={selection&nameField?"masked":""}>{waiting ? row.name : name}</b>
          <span className={selection&emailField?"masked":""}>{waiting ? row.email : email}</span>
        </div>
      </div>
    </div>
  </footer>
}

export default function App() {
    const w = useInstallation()
    const [profile, setProfile] = useState<UserProfile | null>(null)
    const [loadingProfile, setLoadingProfile] = useState(true)
    const profileEpoch = useRef(0)

    useEffect(() => {
        let alive = true
        const epoch = profileEpoch.current

        identityApi.me()
            .then(value => {
                if (alive && epoch === profileEpoch.current) setProfile(value)
            })
            .catch(() => {
                if (alive && epoch === profileEpoch.current) setProfile(null)
            })
            .finally(() => {
                if (alive && epoch === profileEpoch.current) setLoadingProfile(false)
            })

        return () => { alive = false }
    }, [])

    function signedIn(value: UserProfile) {
        profileEpoch.current++
        setProfile(value)
        setLoadingProfile(false)
        location.hash = "#/account"
    }

    function signedOut() {
        profileEpoch.current++
        setLoadingProfile(false)
        setProfile(null)
        location.hash = "#/login"
    }

    const home = w.page === "home"
    const missing = w.page === "not-found"
    const visual = visualRoute(w.page) !== null
    const mainHref = missing && location.pathname !== "/" ? "/#/" : "#/"

    return <div ref={w.holder} className={"frame " + (missing ? "not-found-page" : w.page)}>
        <header>
            <div className="identity">
                <a className="brand-link" href={mainHref} aria-label="Anonymizer, на главную" onClick={() => { if (home) w.reset() }}><Brand/></a>
            </div>
            <nav aria-label="Учётная запись">
                {home ? profile
                    ? <a href="#/account" className="register-link">Мой аккаунт</a>
                    : <>
                        <a href="#/login" className="login-link">Войти</a>
                        <a href="#/register" className="register-link">Регистрация</a>
                    </>
                    : <>
                        {w.page === "account" && profile && <a className="workspace-nav-label" href="#/anonymization">Обезличивание</a>}
                        {w.page === "anonymization" && profile && <a className="workspace-nav-label" href="#/account">Мой аккаунт</a>}
                        <a className="back" href={mainHref}><Icon name="back" size={18}/>На главную</a>
                    </>}
            </nav>
        </header>
        <main>
            <div className="panel">
                {w.page === "home" ? <Preview workspace={w}/>
                    : w.page === "not-found" ? <NotFound/>
                    : w.page === "account" ? <Account profile={profile} loading={loadingProfile} onSignedOut={signedOut}/>
                    : w.page === "anonymization" ? <Suspense fallback={<section className="anon-state"><h1>Обезличивание<span>.</span></h1><p role="status">Загружаем рабочую область…</p></section>}>
                        <Anonymization profile={profile} loading={loadingProfile} onSessionExpired={signedOut}/>
                    </Suspense>
                    : <Auth key={w.page} mode={w.page} onSignedIn={signedIn}/>}
            </div>
            {visual && w.model}
        </main>
        {home && <Monitor workspace={w}/>}
    </div>
}
