import { twMerge, type ClassNameValue } from 'tailwind-merge';

/**
 * Conditional className concatenation. Falsy parts are dropped, so callers can
 * inline `condition && 'class'`, and when two Tailwind classes set the same
 * property the later one wins, so a caller's `className` overrides a
 * component's default instead of racing it in CSS order.
 */
export function cx(...parts: ClassNameValue[]): string {
    return twMerge(parts);
}
