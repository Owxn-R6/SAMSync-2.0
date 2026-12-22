import type { ShowWhenRule } from '../types';

// KEEP IN STEP: backend/SamSyncOrbit.Documents/ShowWhenRule.cs, so the form asks what the document prints.
export function matchesShowWhen(
  rule: ShowWhenRule | null | undefined,
  answers: Record<string, string | string[]>,
): boolean {
  if (!rule) return true;
  const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

  if (rule.field || rule.op) {
    const given = answers[rule.field?.trim() ?? ''];
    const set = (Array.isArray(given) ? given : [given ?? '']).map((v) => v.trim()).filter(Boolean);
    if (set.length === 0) return false;

    const value = rule.value?.trim() ?? '';
    const equals = set.length === 1 && same(set[0], value);
    const op = rule.op?.trim().toLowerCase();
    const passed =
      op === 'isset' ||
      (op === 'equals' && equals) ||
      (op === 'notequals' && !equals) ||
      (op === 'contains' && set.some((v) => same(v, value))) ||
      (op === 'in' && set.some((v) => [...(rule.values ?? []), value].some((c) => c && same(v, c.trim()))));
    if (!passed) return false;
  }
  if (rule.all?.length && !rule.all.every((r) => matchesShowWhen(r, answers))) return false;
  if (rule.any?.length && !rule.any.some((r) => matchesShowWhen(r, answers))) return false;
  return true;
}
