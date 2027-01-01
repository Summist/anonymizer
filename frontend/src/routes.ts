export type Route =
    | "home"
    | "login"
    | "register"
    | "setup"
    | "account"
    | "anonymization"
    | "forgot-password"
    | "request-confirmation"
    | "not-found"

export function resolveRoute(pathname: string, hash: string): Route {
    if (pathname !== "/" && pathname !== "/index.html") {
        return "not-found"
    }

    switch (hash) {
        case "":
        case "#":
        case "#/":
            return "home"
        case "#/login":
            return "login"
        case "#/register":
            return "register"
        case "#/setup":
            return "setup"
        case "#/account":
            return "account"
        case "#/anonymization":
            return "anonymization"
        case "#/forgot-password":
            return "forgot-password"
        case "#/request-confirmation":
            return "request-confirmation"
        default:
            return "not-found"
    }
}

export function visualRoute(route: Route): "home" | "login" | "register" | "setup" | null {
    if (route === "account" || route === "anonymization" || route === "not-found") {
        return null
    }

    if (route === "forgot-password" || route === "request-confirmation") {
        return "login"
    }

    return route
}
