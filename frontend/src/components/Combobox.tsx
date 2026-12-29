// Issue #490: every dropdown is a combobox (type to filter, or open and pick), following the ARIA combobox pattern.
// It takes the same props and <option>/<optgroup> children as a native <select>, so a select becomes a Combobox by
// renaming the tag. KEEP IN STEP with the other app's copy (frontend/ and admin-frontend/).
import {
  Children,
  Fragment,
  isValidElement,
  useEffect,
  useId,
  useRef,
  useLayoutEffect,
  useState,
  type CSSProperties,
  type KeyboardEvent,
  type ReactElement,
  type ReactNode,
} from "react";

interface Option {
  value: string;
  label: string;
  disabled: boolean;
  group?: string;
  /** Extra text the typed filter also matches (data-search on an option). */
  search?: string;
  /** Show how many options are listed under this heading (data-count on an optgroup). */
  count?: boolean;
}

/** What onChange receives: shaped like a select's change event, so existing handlers keep working. */
export interface ComboboxChange {
  target: { value: string; id: string };
  currentTarget: { value: string; id: string };
}

interface Props {
  value?: string | number;
  defaultValue?: string;
  onChange?: (e: ComboboxChange) => void;
  /** <option> and <optgroup> elements, as inside a <select>. */
  children?: ReactNode;
  /** Typed text is the value; options are only suggestions. Only for fields that allow any text. */
  allowFreeText?: boolean;
  /** Show the options as given, without filtering by the typed text (the caller already matched them). */
  filtered?: boolean;
  id?: string;
  className?: string;
  style?: CSSProperties;
  disabled?: boolean;
  required?: boolean;
  placeholder?: string;
  "aria-label"?: string;
  "aria-describedby"?: string;
}

function textOf(node: ReactNode): string {
  if (node == null || typeof node === "boolean") return "";
  if (typeof node === "string" || typeof node === "number") return String(node);
  if (Array.isArray(node)) return node.map(textOf).join("");
  if (isValidElement<{ children?: ReactNode }>(node))
    return textOf(node.props.children);
  return "";
}

function readOptions(
  children: ReactNode,
  group?: string,
  out: Option[] = [],
  count?: boolean,
): Option[] {
  Children.forEach(children, (child) => {
    if (!isValidElement(child)) return;
    const el = child as ReactElement<{
      value?: string | number;
      children?: ReactNode;
      disabled?: boolean;
      label?: string;
      "data-search"?: string;
      "data-count"?: boolean;
    }>;
    if (el.type === "option") {
      const label = textOf(el.props.children);
      out.push({
        value: el.props.value === undefined ? label : String(el.props.value),
        label,
        disabled: !!el.props.disabled,
        group,
        search: el.props["data-search"],
        count,
      });
    } else if (el.type === "optgroup") {
      readOptions(el.props.children, el.props.label, out, el.props["data-count"]);
    } else if (el.type === Fragment) {
      readOptions(el.props.children, group, out, count);
    }
  });
  return out;
}

export function Combobox({
  value,
  defaultValue,
  onChange,
  children,
  allowFreeText = false,
  filtered = false,
  id,
  className,
  style,
  disabled,
  required,
  placeholder,
  "aria-label": ariaLabel,
  "aria-describedby": ariaDescribedBy,
}: Props) {
  const autoId = useId();
  const inputId = id ?? `cb${autoId}`;
  const listId = `${inputId}-list`;
  const input = useRef<HTMLInputElement>(null);
  const boxRef = useRef<HTMLSpanElement>(null);
  const listRef = useRef<HTMLUListElement>(null);
  const [inner, setInner] = useState(defaultValue ?? "");
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState<string | null>(null); // null while the user isn't typing
  const [active, setActive] = useState(-1);

  const current = value === undefined ? inner : String(value);
  const options = readOptions(children);
  const selected = options.find((o) => o.value === current);
  // Like a select, an unknown value shows the first option, unless any text is allowed
  const shown = allowFreeText
    ? current
    : ((selected ?? options.find((o) => !o.disabled))?.label ?? "");
  const q = (query ?? "").trim().toLowerCase();
  const visible =
    q && !filtered
      ? options.filter(
          (o) =>
            o.label.toLowerCase().includes(q) ||
            o.search?.toLowerCase().includes(q),
        )
      : options;
  // A disabled option is never the keyboard's target
  const at = visible[active]?.disabled
    ? visible.findIndex((o) => !o.disabled)
    : active;
  const optionId = (i: number) => `${inputId}-o${i}`;

  // A required select with nothing chosen fails form validation, so this must too
  useEffect(() => {
    input.current?.setCustomValidity(
      required && !current ? "Please choose an item in the list." : "",
    );
  }, [required, current]);

  useEffect(() => {
    if (open && at >= 0)
      document
        .getElementById(optionId(at))
        ?.scrollIntoView?.({ block: "nearest" });
  });

  const emit = (v: string) => {
    const target = { value: v, id: inputId };
    onChange?.({ target, currentTarget: target });
  };

  const commit = (o: Option | undefined) => {
    if (o && !o.disabled) {
      setInner(o.value);
      if (o.value !== current) emit(o.value);
    }
    setQuery(null);
    setOpen(false);
  };

  const step = (from: number, by: number) => {
    for (let i = from + by; i >= 0 && i < visible.length; i += by)
      if (!visible[i].disabled) return i;
    return from;
  };

  const openList = () => {
    setOpen(true);
    setActive(
      Math.max(
        0,
        visible.findIndex((o) => o.value === current),
      ),
    );
  };

  // Issue #534: until the user types, the field shows the chosen label, and the caret can sit inside it (after a pick or
  // a second click). Selecting it all first makes the browser replace it, so "gr" searches for "gr", not "Applegr".
  const replaceLabel = (el: HTMLInputElement) => {
    if (query === null && !allowFreeText) el.select();
  };

  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    // Unidentified and Process are what mobile keyboards and IMEs send for typed text
    if (
      (e.key.length === 1 && !e.ctrlKey && !e.metaKey) ||
      ["Backspace", "Delete", "Unidentified", "Process"].includes(e.key)
    )
      replaceLabel(e.currentTarget);
    switch (e.key) {
      case "ArrowDown":
      case "ArrowUp":
        e.preventDefault();
        if (!open || e.altKey) openList();
        else setActive(step(at, e.key === "ArrowDown" ? 1 : -1));
        break;
      case "Home":
      case "End":
        if (!open) return;
        e.preventDefault();
        setActive(e.key === "Home" ? step(-1, 1) : step(visible.length, -1));
        break;
      case "Enter":
        if (!open) return;
        e.preventDefault(); // choosing an option must not submit the form
        commit(visible[at]);
        break;
      case "Escape":
        if (!open && query === null) return;
        e.preventDefault();
        e.stopPropagation(); // close the list, not the drawer it sits in
        setQuery(null);
        setOpen(false);
        break;
      case "Tab":
        if (open && query !== null && at >= 0) commit(visible[at]);
        break;
    }
  };

  const groupStarts = (i: number) =>
    visible[i].group !== undefined &&
    visible[i].group !== visible[i - 1]?.group;
  const showList = open && !disabled && (visible.length > 0 || !allowFreeText);

  // Issue #599: position the open list relative to the viewport so overflow: hidden/auto parents never clip options,
  // and flip above the input when there is little room below.
  useLayoutEffect(() => {
    const list = listRef.current;
    if (!list) return;
    const clear = () => {
      list.style.position = "";
      list.style.top = "";
      list.style.bottom = "";
      list.style.left = "";
      list.style.minWidth = "";
      list.style.maxWidth = "";
      list.style.maxHeight = "";
    };
    if (!showList) {
      clear();
      return;
    }
    const positionList = () => {
      const box = boxRef.current;
      if (!box) return;
      const rect = box.getBoundingClientRect();
      if (rect.width === 0 && rect.height === 0) {
        clear();
        return;
      }
      const vw = window.innerWidth;
      const vh = window.innerHeight;
      const gap = 4;
      const margin = 8;
      const preferredMax = 260;
      const spaceBelow = Math.max(0, vh - rect.bottom - gap - margin);
      const spaceAbove = Math.max(0, rect.top - gap - margin);
      const openUp =
        spaceBelow < Math.min(preferredMax, 180) && spaceAbove > spaceBelow;
      const maxHeight = Math.max(
        80,
        Math.min(preferredMax, openUp ? spaceAbove : spaceBelow),
      );
      const minWidth = Math.min(rect.width, Math.max(0, vw - margin * 2));
      const maxWidth = Math.min(480, Math.max(0, vw - margin * 2));
      const left = Math.max(
        margin,
        Math.min(rect.left, vw - margin - minWidth),
      );
      list.style.position = "fixed";
      list.style.left = `${left}px`;
      list.style.minWidth = `${minWidth}px`;
      list.style.maxWidth = `${maxWidth}px`;
      list.style.maxHeight = `${maxHeight}px`;
      list.style.top = openUp ? "auto" : `${rect.bottom + gap}px`;
      list.style.bottom = openUp
        ? `${Math.max(margin, vh - rect.top + gap)}px`
        : "auto";
    };
    positionList();
    window.addEventListener("resize", positionList);
    window.addEventListener("scroll", positionList, {
      capture: true,
      passive: true,
    });
    return () => {
      window.removeEventListener("resize", positionList);
      window.removeEventListener("scroll", positionList, true);
    };
  }, [showList, visible.length]);

  return (
    <span
      ref={boxRef}
      className={`combobox${className ? ` ${className}` : ""}${disabled ? " is-disabled" : ""}`}
      style={style}
    >
      <input
        ref={input}
        id={inputId}
        type="text"
        role="combobox"
        autoComplete="off"
        spellCheck={false}
        aria-label={ariaLabel}
        aria-describedby={ariaDescribedBy}
        aria-required={required || undefined}
        aria-autocomplete="list"
        aria-expanded={showList}
        aria-controls={listId}
        aria-activedescendant={
          showList && at >= 0 && visible[at]
            ? optionId(at)
            : undefined
        }
        // Draft keeping (draftKeeper) would put back typed filter text, which isn't a value
        data-no-keep={allowFreeText ? undefined : ""}
        disabled={disabled}
        placeholder={placeholder}
        size={Math.min(
          40,
          Math.max(4, ...options.map((o) => o.label.length), shown.length),
        )}
        value={query ?? shown}
        onFocus={(e) => e.currentTarget.select()}
        onClick={() => (open ? setOpen(false) : openList())}
        onChange={(e) => {
          setQuery(e.target.value);
          setOpen(true);
          setActive(0);
          if (allowFreeText) {
            setInner(e.target.value);
            emit(e.target.value);
          }
        }}
        onBlur={() => {
          setQuery(null);
          setOpen(false);
        }}
        onKeyDown={onKeyDown}
        onPaste={(e) => replaceLabel(e.currentTarget)}
      />
      <ul
        ref={listRef}
        id={listId}
        role="listbox"
        aria-label={ariaLabel}
        className="combobox-list"
        hidden={!showList}
      >
        {showList && visible.length === 0 && (
          <li role="presentation" className="combobox-empty">
            No matches
          </li>
        )}
        {/* Kept in the page while closed (hidden), so the choices can be read like a select's */}
        {visible.map((o, i) => (
          <Fragment key={`${o.group ?? ""}|${o.value}|${i}`}>
            {groupStarts(i) && (
              <li
                id={`${listId}-g${i}`}
                role="presentation"
                className="combobox-group"
              >
                {o.group}
                {o.count &&
                  ` (${visible.filter((v) => v.group === o.group).length})`}
              </li>
            )}
            <li
              id={optionId(i)}
              role="option"
              data-value={o.value}
              aria-selected={o.value === current}
              aria-disabled={o.disabled || undefined}
              // Headings are presentational, so each option names its own
              aria-describedby={
                o.group === undefined
                  ? undefined
                  : `${listId}-g${visible.findIndex((v) => v.group === o.group)}`
              }
              className={i === at ? "active" : undefined}
              onMouseDown={(e) => e.preventDefault()} // keep focus in the input
              onMouseEnter={() => !o.disabled && setActive(i)}
              onClick={() => commit(o)}
            >
              {o.label}
            </li>
          </Fragment>
        ))}
      </ul>
    </span>
  );
}
