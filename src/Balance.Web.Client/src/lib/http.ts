/**
 * Thin fetch helper that surfaces backend RFC 9457 ProblemDetails as a typed
 * Error. The label is used in the error message when the server didn't supply
 * a useful detail/title (e.g. raw 5xx, network failure).
 *
 * `fieldErrors` is populated when the response is a ValidationProblemDetails
 * (FluentValidation 400s) — keys are property paths, values are the messages
 * for that field. Forms render these inline via `<FieldError name="...">`;
 * everything else surfaces in a form-level banner or a toast.
 */
export class ApiError extends Error {
    readonly status: number;
    readonly code: string | null;
    readonly fieldErrors: Record<string, string[]> | null;

    constructor(
        message: string,
        status: number,
        code: string | null,
        fieldErrors: Record<string, string[]> | null,
    ) {
        super(message);
        this.name = 'ApiError';
        this.status = status;
        this.code = code;
        this.fieldErrors = fieldErrors;
    }
}

type ProblemDetails = {
    title?: string;
    detail?: string;
    status?: number;
    code?: string;
    errors?: Record<string, string[]>;
};

/**
 * ASP.NET Core antiforgery uses a paired token: an HttpOnly cookie token plus a request
 * token the client must send as `X-XSRF-TOKEN` on writes. The request token is the JSON
 * body of `/api/antiforgery/token`; it is cached in module memory (not localStorage,
 * which XSS can read) and refreshed whenever the server rejects a write as 400 Bad
 * Request (typically after an identity change).
 */
let cachedRequestToken: string | null = null;
let inflightTokenFetch: Promise<string> | null = null;

const baseRequestInit: RequestInit = { credentials: 'same-origin' };

async function fetchRequestToken(signal?: AbortSignal): Promise<string> {
    if (inflightTokenFetch) return inflightTokenFetch;
    inflightTokenFetch = (async () => {
        try {
            const response = await fetch('/api/antiforgery/token', {
                ...baseRequestInit,
                signal,
            });
            if (!response.ok) {
                throw new ApiError(
                    `Failed to fetch antiforgery token (${response.status})`,
                    response.status,
                    null,
                    null,
                );
            }
            const body = (await response.json()) as { token: string };
            cachedRequestToken = body.token;
            return body.token;
        } finally {
            inflightTokenFetch = null;
        }
    })();
    return inflightTokenFetch;
}

/**
 * Refreshes the cached antiforgery request token. Call after any operation that changes
 * the caller's identity (login, logout, setup): the server's tokens are bound to the
 * current user, so the previously cached token fails validation after a transition.
 */
export async function refreshAntiforgeryToken(signal?: AbortSignal): Promise<void> {
    cachedRequestToken = null;
    await fetchRequestToken(signal);
}

type QueryValue = string | number | readonly string[] | null | undefined;

/**
 * Appends a query string to `path`. Null, undefined and empty-string values are
 * left out, so optional filters need no `if` of their own; an array repeats its key.
 */
export function withQuery(path: string, params: Record<string, QueryValue>): string {
    const search = new URLSearchParams();
    for (const [key, value] of Object.entries(params)) {
        if (value === null || value === undefined || value === '') continue;
        if (typeof value === 'object') {
            for (const item of value) search.append(key, item);
        } else {
            search.set(key, String(value));
        }
    }
    const query = search.toString();
    return query === '' ? path : `${path}?${query}`;
}

/** Parses a JSON response body, or yields `undefined` for an empty (e.g. 204) one. */
async function readBody<T>(response: Response): Promise<T> {
    const text = await response.text();
    return (text === '' ? undefined : JSON.parse(text)) as T;
}

export async function getJson<T>(
    url: string,
    signal: AbortSignal | undefined,
    label: string,
): Promise<T> {
    const response = await fetch(url, { ...baseRequestInit, signal });
    if (!response.ok) {
        throw await toApiError(response, label);
    }
    return readBody<T>(response);
}

type RequestBody = { payload: BodyInit; contentType?: string };

const json = (body: unknown): RequestBody => ({
    payload: JSON.stringify(body),
    contentType: 'application/json',
});

/**
 * Sends a mutating request with the X-XSRF-TOKEN header attached. If the server
 * rejects it with 400 (typical when the identity-bound antiforgery token is stale),
 * the token is refetched and the request retried once before the failure surfaces.
 */
async function send<T>(
    method: 'POST' | 'PUT' | 'PATCH' | 'DELETE',
    url: string,
    body: RequestBody | null,
    label: string,
    signal?: AbortSignal,
): Promise<T> {
    async function attempt(): Promise<Response> {
        const token = cachedRequestToken ?? (await fetchRequestToken(signal));
        const headers: Record<string, string> = { 'X-XSRF-TOKEN': token };
        if (body?.contentType) headers['Content-Type'] = body.contentType;
        return fetch(url, {
            ...baseRequestInit,
            method,
            headers,
            body: body?.payload ?? null,
            signal,
        });
    }

    let response = await attempt();
    if (response.status === 400 && cachedRequestToken) {
        // Drain the failing body so the connection is released, then retry once.
        await response.text().catch(() => undefined);
        cachedRequestToken = null;
        response = await attempt();
    }
    if (!response.ok) {
        throw await toApiError(response, label);
    }
    return readBody<T>(response);
}

export function postJson<T = void>(
    url: string,
    body: unknown,
    label: string,
    signal?: AbortSignal,
): Promise<T> {
    return send<T>('POST', url, json(body), label, signal);
}

export function putJson<T = void>(
    url: string,
    body: unknown,
    label: string,
    signal?: AbortSignal,
): Promise<T> {
    return send<T>('PUT', url, json(body), label, signal);
}

/** RFC 6902 JSON Patch: `patch` is the operation list from fast-json-patch's `compare()`. */
export function patchJson<T>(
    url: string,
    patch: unknown,
    label: string,
    signal?: AbortSignal,
): Promise<T> {
    const body = { payload: JSON.stringify(patch), contentType: 'application/json-patch+json' };
    return send<T>('PATCH', url, body, label, signal);
}

/** PATCH with a plain JSON body, for endpoints that take a replacement payload. */
export function patchJsonBody<T>(
    url: string,
    body: unknown,
    label: string,
    signal?: AbortSignal,
): Promise<T> {
    return send<T>('PATCH', url, json(body), label, signal);
}

export function deleteJson<T = void>(url: string, label: string, signal?: AbortSignal): Promise<T> {
    return send<T>('DELETE', url, null, label, signal);
}

export function postFormData<T>(
    url: string,
    formData: FormData,
    label: string,
    signal?: AbortSignal,
): Promise<T> {
    return send<T>('POST', url, { payload: formData }, label, signal);
}

async function toApiError(response: Response, label: string): Promise<ApiError> {
    const fallback = `Failed to ${label} (${response.status})`;
    const contentType = response.headers.get('content-type') ?? '';
    if (!contentType.includes('json')) {
        return new ApiError(fallback, response.status, null, null);
    }
    try {
        const problem = (await response.json()) as ProblemDetails;
        const message = problem.detail ?? problem.title ?? fallback;
        const fieldErrors = problem.errors ?? null;
        return new ApiError(message, response.status, problem.code ?? null, fieldErrors);
    } catch {
        return new ApiError(fallback, response.status, null, null);
    }
}
