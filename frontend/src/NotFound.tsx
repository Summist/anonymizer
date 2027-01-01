import "./not-found.css"

const layers = Array.from({ length: 10 }, (_, index) => 10 - index)

function ErrorSculpture() {
    return (
        <svg
            className="not-found-sculpture"
            viewBox="0 0 720 430"
            fill="none"
            aria-hidden="true"
            focusable="false"
        >
            <defs>
                <path
                    id="not-found-four"
                    d="M72 2H119V126H139V166H119V214H74V166H0V127L72 2ZM74 66L41 126H74V66Z"
                    fillRule="evenodd"
                />
                <path
                    id="not-found-zero"
                    d="M31 2H103C121 2 135 16 135 34V182C135 200 121 214 103 214H31C13 214 0 200 0 182V34C0 16 13 2 31 2ZM48 43C45 43 43 46 43 49V167C43 171 45 173 48 173H87C90 173 92 171 92 167V49C92 46 90 43 87 43H48Z"
                    fillRule="evenodd"
                />
                <linearGradient id="not-found-metal" x1="9" y1="3" x2="145" y2="208" gradientUnits="userSpaceOnUse">
                    <stop stopColor="#f5f7f9" />
                    <stop offset=".22" stopColor="#a4abb4" />
                    <stop offset=".47" stopColor="#e5e9ec" />
                    <stop offset=".68" stopColor="#868d97" />
                    <stop offset="1" stopColor="#3d444e" />
                </linearGradient>
                <linearGradient id="not-found-dark" x1="13" y1="1" x2="128" y2="211" gradientUnits="userSpaceOnUse">
                    <stop stopColor="#969da5" />
                    <stop offset=".34" stopColor="#2c323b" />
                    <stop offset=".6" stopColor="#535c66" />
                    <stop offset="1" stopColor="#17191c" />
                </linearGradient>
                <linearGradient id="not-found-orange" x1="4" y1="0" x2="137" y2="214" gradientUnits="userSpaceOnUse">
                    <stop stopColor="#ffbd6d" />
                    <stop offset=".27" stopColor="#ff7629" />
                    <stop offset=".52" stopColor="#fb5719" />
                    <stop offset="1" stopColor="#b93000" />
                </linearGradient>
                <filter id="not-found-shadow" x="-40%" y="-200%" width="180%" height="500%">
                    <feGaussianBlur stdDeviation="17" />
                </filter>
            </defs>

            <g filter="url(#not-found-shadow)">
                <ellipse cx="166" cy="329" rx="99" ry="14" fill="#3d454d" opacity=".23" />
                <ellipse cx="352" cy="329" rx="94" ry="13" fill="#a74720" opacity=".22" />
                <ellipse cx="536" cy="329" rx="105" ry="14" fill="#3d454d" opacity=".23" />
            </g>

            <g transform="translate(111 91) matrix(.98 -.045 -.17 1 0 0)">
                {layers.map(layer => (
                    <use
                        key={layer}
                        href="#not-found-four"
                        transform={`translate(${layer * 2.6} ${-layer * 1.05})`}
                        fill={layer % 3 === 0 ? "#fd7a36" : "#69717c"}
                        stroke="#d7dee5"
                        strokeWidth=".9"
                    />
                ))}
                <use href="#not-found-four" fill="url(#not-found-metal)" stroke="#e9edf0" strokeWidth="1.5" />
                <path d="M73 9H113V126" stroke="#fff" strokeWidth="1.6" opacity=".72" />
            </g>

            <g transform="translate(291 91) matrix(.98 -.045 -.17 1 0 0)">
                {layers.map(layer => (
                    <use
                        key={layer}
                        href="#not-found-zero"
                        transform={`translate(${layer * 2.6} ${-layer * 1.05})`}
                        fill={layer % 2 === 0 ? "#e34d0b" : "#be3505"}
                        stroke="#ffb36b"
                        strokeWidth=".85"
                    />
                ))}
                <use href="#not-found-zero" fill="url(#not-found-orange)" stroke="#ffb46f" strokeWidth="1.5" />
                <path d="M11 45V33Q11 13 34 12H102" stroke="#ffe0b0" strokeWidth="2" opacity=".76" />
                <path d="M49 176H89Q96 176 96 166V51" stroke="#ffad67" strokeWidth="1.35" opacity=".75" />
            </g>

            <g transform="translate(477 91) matrix(.98 -.045 -.17 1 0 0)">
                {layers.map(layer => (
                    <use
                        key={layer}
                        href="#not-found-four"
                        transform={`translate(${layer * 2.6} ${-layer * 1.05})`}
                        fill={layer % 3 === 0 ? "#ff7733" : "#505760"}
                        stroke="#a9b0ba"
                        strokeWidth=".9"
                    />
                ))}
                <use href="#not-found-four" fill="url(#not-found-dark)" stroke="#aeb5be" strokeWidth="1.35" />
                <path d="M73 9H113V126" stroke="#dfe4ea" strokeWidth="1.4" opacity=".62" />
            </g>
        </svg>
    )
}

export default function NotFound() {
    return (
        <section className="not-found" aria-labelledby="heading">
            <div className="not-found-copy">
                <h1 id="heading" tabIndex={-1}>
                    Страница не найдена<span>.</span>
                </h1>
                <p className="not-found-description">
                    Возможно, адрес изменился или страница была удалена.
                    Вернитесь на главную, чтобы продолжить работу.
                </p>
                <a className="primary not-found-action" href="/#/">
                    На главную
                    <svg
                        width="20"
                        height="20"
                        viewBox="0 0 24 24"
                        fill="none"
                        stroke="currentColor"
                        strokeWidth="1.75"
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        aria-hidden="true"
                    >
                        <path d="M4 12h16m-6-6 6 6-6 6" />
                    </svg>
                </a>
            </div>
            <div className="not-found-art">
                <ErrorSculpture />
                <span className="not-found-caption">Ошибка 404</span>
            </div>
        </section>
    )
}
