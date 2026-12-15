
async function csrfRequestInterceptor(request) {
    const url = new URL(request.url, window.location.origin);
    const method = (request.method || "GET").toUpperCase();

    const csrfEndpoints = [
        "/api/auth/register",
        "/api/auth/login",
        "/api/auth/refresh",
        "/api/auth/logout"
    ];

    if (method !== "POST" || !csrfEndpoints.includes(url.pathname)) {
        return request;
    }

    // Get a fresh CSRF token before the protected request.
    const response = await fetch("/api/auth/csrf", {
        method: "GET",
        credentials: "same-origin",
        cache: "no-store"
    });

    if (!response.ok) {
        throw new Error("Failed to obtain CSRF token: " + response.status);
    }

    const data = await response.json();

    request.headers = request.headers || {};
    request.headers["X-CSRF-TOKEN"] = data.token;
    request.credentials = "same-origin";

    console.log("CSRF token attached to:", url.pathname);

    return request;
}
