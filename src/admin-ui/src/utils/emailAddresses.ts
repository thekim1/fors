/** The addresses in a text field: one per line, or separated by commas or semicolons as copied from a mail program. */
export const splitAddresses = (text: string): string[] => text.split(/[\n,;]/).map((a) => a.trim()).filter(Boolean)
