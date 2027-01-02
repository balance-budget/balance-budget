import { describe, expect, it } from 'vitest';
import { parseDate, parsePage, parseString } from './routeSearch';

describe('parsePage', () => {
    it('accepts a positive integer', () => {
        expect(parsePage(3)).toBe(3);
        expect(parsePage('3')).toBe(3);
    });

    it('falls back to the first page for anything else', () => {
        expect(parsePage(0)).toBe(1);
        expect(parsePage(2.5)).toBe(1);
        expect(parsePage('abc')).toBe(1);
        expect(parsePage(undefined)).toBe(1);
    });
});

describe('parseString', () => {
    it('keeps a string and falls back to empty for anything else', () => {
        expect(parseString('groceries')).toBe('groceries');
        expect(parseString(42)).toBe('');
        expect(parseString(undefined)).toBe('');
    });
});

describe('parseDate', () => {
    it('accepts a YYYY-MM-DD string', () => {
        expect(parseDate('2026-05-15')).toBe('2026-05-15');
    });

    it('falls back to empty for anything else', () => {
        expect(parseDate('15-05-2026')).toBe('');
        expect(parseDate(42)).toBe('');
        expect(parseDate(undefined)).toBe('');
    });
});
