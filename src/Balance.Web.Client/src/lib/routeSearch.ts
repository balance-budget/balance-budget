/**
 * Shared coercion for URL search params. Each route's `validateSearch` composes
 * these so the "page ≥ 1, default 1 / q is a string, default ''" rules live in
 * one place.
 *
 * A route's search input is its output with every key optional (`SearchInput`):
 * links may leave a parameter out, and the route's `stripSearchParams` middleware
 * drops parameters that equal their default, so URLs carry only what was chosen.
 */

import type { SearchSchemaInput } from '@tanstack/react-router';

/** The search input a route accepts for search output `T`. */
export type SearchInput<T> = Partial<T> & SearchSchemaInput;

/** The common search-param shape for a paged, searchable list route. */
export type PageQSearch = { page: number; q: string };

export const PAGE_Q_DEFAULTS: PageQSearch = { page: 1, q: '' };

/** Coerce a raw URL search value into a 1-based page number (defaults to 1). */
export function parsePage(raw: unknown): number {
    const candidate = Number(raw);
    return Number.isInteger(candidate) && candidate >= 1 ? candidate : 1;
}

/** Coerce a raw URL search value into a string, such as a query or an id (defaults to ''). */
export function parseString(raw: unknown): string {
    return typeof raw === 'string' ? raw : '';
}

/** Coerce a raw URL search value into a `yyyy-MM-dd` date string (defaults to ''). */
export function parseDate(raw: unknown): string {
    return typeof raw === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(raw) ? raw : '';
}
