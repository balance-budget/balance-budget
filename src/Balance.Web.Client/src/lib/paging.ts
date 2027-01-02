import { toNumber } from './money';

export type Page<T> = {
    items: T[];
    totalCount: number;
};

/** Maps a paged wire response's items and normalizes its total. */
export function toPage<TWire, T>(
    wire: { items: TWire[]; totalCount: number | string },
    map: (item: TWire) => T,
): Page<T> {
    return { items: wire.items.map(map), totalCount: toNumber(wire.totalCount) };
}
