/** Copies, and says so only if it worked: a one-time secret must not look copied when it was not. */
export async function copyText(
  text: string,
  onToast: (msg: string, kind?: 'info' | 'error') => void,
  copied: string,
): Promise<void> {
  try {
    await navigator.clipboard.writeText(text);
    onToast(copied);
  } catch {
    onToast('Could not copy. Select the text and copy it by hand.', 'error');
  }
}
