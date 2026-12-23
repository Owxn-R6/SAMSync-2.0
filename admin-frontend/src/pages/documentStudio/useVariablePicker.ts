import React, { useMemo, useRef, useState } from 'react';
import { copyText } from '../../utils/copyText';
import { DocumentVariableCatalog } from '../../types';
import { TemplateComposer } from './useTemplateComposer';

type Toast = (msg: string, kind?: 'info' | 'error') => void;

export type RegisterEditableField = (
  label: string,
  applyValue: (nextVal: string) => void
) => (e: React.FocusEvent<HTMLInputElement | HTMLTextAreaElement>) => void;

/** Variable chip filtering and click-to-insert of {{variable}} tokens into the last focused field. */
export function useVariablePicker(
  variables: DocumentVariableCatalog | null,
  composer: Pick<TemplateComposer, 'currentBlock' | 'updateBlockAt' | 'selectedSectionIdx' | 'selectedBlockIdx'>,
  onToast: Toast
) {
  const [varSearch, setVarSearch] = useState('');
  const [varCategory, setVarCategory] = useState('All');
  const activeFieldRef = useRef<{
    el: HTMLInputElement | HTMLTextAreaElement;
    applyValue: (nextVal: string) => void;
    label: string;
  } | null>(null);
  const [activeFieldLabel, setActiveFieldLabel] = useState<string>('Block body / template');

  const variableCategories = useMemo(() => {
    const cats = new Set<string>(['All']);
    for (const v of variables?.variables ?? []) {
      cats.add(v.category);
    }
    return Array.from(cats);
  }, [variables]);

  const filteredVariables = useMemo(() => {
    const list = variables?.variables ?? [];
    const term = varSearch.trim().toLowerCase();
    return list
      .filter((v) => varCategory === 'All' || v.category === varCategory)
      .filter(
        (v) =>
          !term ||
          v.key.toLowerCase().includes(term) ||
          v.description.toLowerCase().includes(term) ||
          v.legacyAliases.some((a) => a.toLowerCase().includes(term))
      )
      .slice(0, 80);
  }, [variables, varCategory, varSearch]);

  // Track active input/textarea for click-to-insert {{variable}} chips
  const registerEditableField: RegisterEditableField = (label, applyValue) => (e) => {
    activeFieldRef.current = { el: e.currentTarget, applyValue, label };
    setActiveFieldLabel(label);
  };

  const handleInsertVariableChip = (variableKey: string) => {
    const token = `{{${variableKey}}}`;
    const target = activeFieldRef.current;
    if (target && document.body.contains(target.el)) {
      const el = target.el;
      const start = el.selectionStart ?? el.value.length;
      const end = el.selectionEnd ?? el.value.length;
      const nextVal = el.value.slice(0, start) + token + el.value.slice(end);
      target.applyValue(nextVal);
      window.requestAnimationFrame(() => {
        el.focus();
        const cursor = start + token.length;
        el.setSelectionRange(cursor, cursor);
      });
      onToast(`Inserted ${token} into ${target.label}`);
      return;
    }

    // Fallback: append into active block's primary template field if applicable
    const { currentBlock, updateBlockAt, selectedSectionIdx, selectedBlockIdx } = composer;
    if (currentBlock) {
      if (currentBlock.type === 'HeadingNarrative') {
        updateBlockAt(selectedSectionIdx, selectedBlockIdx, (b) => ({
          ...b,
          bodyTemplate: `${b.bodyTemplate ?? ''}${b.bodyTemplate ? ' ' : ''}${token}`,
        }));
        onToast(`Appended ${token} to narrative body`);
        return;
      }
      if (currentBlock.type === 'CustomHtml') {
        updateBlockAt(selectedSectionIdx, selectedBlockIdx, (b) => ({
          ...b,
          htmlContent: `${b.htmlContent ?? ''}${token}`,
        }));
        onToast(`Appended ${token} to Custom HTML`);
        return;
      }
    }

    void copyText(token, onToast, `Copied ${token} to clipboard`);
  };

  return {
    varSearch,
    setVarSearch,
    varCategory,
    setVarCategory,
    variableCategories,
    filteredVariables,
    activeFieldLabel,
    registerEditableField,
    handleInsertVariableChip,
  };
}

export type VariablePicker = ReturnType<typeof useVariablePicker>;
