/* eslint-disable react-refresh/only-export-components -- test helper module, not HMR-relevant. */
import type { ReactElement, ReactNode } from 'react';
import { render as rtlRender, type RenderOptions } from '@testing-library/react';
import { QueryClient, QueryClientProvider, type QueryKey } from '@tanstack/react-query';
import { I18nProvider } from '@lingui/react';
import {
    createMemoryHistory,
    createRootRoute,
    createRouter,
    RouterProvider,
    type AnyRouter,
} from '@tanstack/react-router';
import { RouterProvider as AriaRouterProvider } from 'react-aria-components';
import { i18n } from './i18n/i18n';
import { ariaRouterProps } from './lib/router';

/** Query cache entries to seed before rendering: `[queryKey, data]` pairs. */
export type QueryData = readonly (readonly [QueryKey, unknown])[];

type ProviderOptions = { queryData?: QueryData };

/** A query client for tests: no retries, and seeded data never goes stale. */
export function createTestQueryClient(queryData: QueryData = []): QueryClient {
    const queryClient = new QueryClient({
        defaultOptions: { queries: { retry: false, staleTime: Infinity } },
    });
    for (const [key, data] of queryData) queryClient.setQueryData(key, data);
    return queryClient;
}

function memoryRouter(component?: () => ReactNode) {
    return createRouter({
        routeTree: createRootRoute({ component }),
        history: createMemoryHistory({ initialEntries: ['/'] }),
    });
}

// What the app wraps every screen in: the query cache, the Lingui catalog (so
// <Trans>/useLingui render their English source), and the bridge that resolves
// React Aria `href`s through the router.
function Providers({
    queryClient,
    router,
    children,
}: {
    queryClient: QueryClient;
    router: AnyRouter;
    children: ReactNode;
}) {
    return (
        <QueryClientProvider client={queryClient}>
            <I18nProvider i18n={i18n}>
                <AriaRouterProvider {...ariaRouterProps(router)}>{children}</AriaRouterProvider>
            </I18nProvider>
        </QueryClientProvider>
    );
}

/**
 * The router `render` resolves links through. It has no routes: `buildLocation`
 * still interpolates `to` + params + search, which is all the anchors under test
 * need, and it keeps the route tree out of component tests.
 */
export const testRouter = memoryRouter();

/** Renders a component inside the app's providers. */
function render(
    ui: ReactElement,
    { queryData, ...options }: ProviderOptions & Omit<RenderOptions, 'wrapper'> = {},
) {
    const queryClient = createTestQueryClient(queryData);
    return rtlRender(ui, {
        wrapper: ({ children }) => (
            <Providers queryClient={queryClient} router={testRouter}>
                {children}
            </Providers>
        ),
        ...options,
    });
}

/**
 * Renders a screen as the only route of a memory router at `/`, for components
 * that use TanStack Router hooks or links. Returns the router so a test can assert
 * where a press navigated.
 */
export function renderRoute(component: () => ReactNode, { queryData }: ProviderOptions = {}) {
    const queryClient = createTestQueryClient(queryData);
    const router = memoryRouter(component);
    const result = rtlRender(
        <Providers queryClient={queryClient} router={router}>
            <RouterProvider router={router} />
        </Providers>,
    );
    return { ...result, router };
}

export * from '@testing-library/react';
export { render };
