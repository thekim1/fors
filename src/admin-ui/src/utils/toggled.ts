/** `list` with `item` last when `on`, else without it. */
export const toggled = <T>(list: readonly T[], item: T, on: boolean): T[] => (on ? [...list, item] : list.filter((x) => x !== item))
