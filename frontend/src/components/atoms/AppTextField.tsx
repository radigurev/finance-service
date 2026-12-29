import { forwardRef, useState } from 'react';
import { TextField, type TextFieldProps } from '@mui/material';
import { useLayoutStore } from '@/shared/stores/layout';

/** Currency text before or after a pasted number, such as "€" or " лв.". */
const CURRENCY_TEXT = /^[\p{L}\p{Sc}\s]+|[\p{L}\p{Sc}][\p{L}\p{Sc}\s.]*$/gu;

/** One number, possibly unfinished: digits or groups of three, then at most one decimal separator. */
const NUMBER_TEXT = /^-?(?:\d*|0*\d{1,3}([., \u00a0\u202f])\d{3}(?:\1\d{3})*)(?:[.,]\d*)?$/;

/** Rewrites number text with a decimal point, without thousands separators and leading zeros. */
function toPlainNumber(text: string): string {
  const last = Math.max(text.lastIndexOf('.'), text.lastIndexOf(','));
  const after = text.slice(last + 1);
  const groupsThousands = text.indexOf(text[last]) < last && after.length === 3;
  const isDecimal = last >= 0 && !groupsThousands;
  const whole = isDecimal ? text.slice(0, last) : text;
  const fraction = isDecimal ? `.${after}` : '';
  const plain = whole.replace(/[.,]/g, '').replace(/^(-?)0+(?=\d)/, '$1') + fraction;
  return plain.replace(/[.-]+$/, '');
}

/** Keeps the typed text of a decimal field and hands the form a plain number. */
function useDecimalText({
  value,
  onChange,
  onBlur,
  inputProps
}: TextFieldProps): Pick<TextFieldProps, 'type' | 'value' | 'inputProps' | 'onChange' | 'onBlur'> {
  const [text, setText] = useState<string | null>(null);
  return {
    type: 'text',
    value: text !== null && Number(toPlainNumber(text)) === Number(value) ? text : value,
    inputProps: { ...inputProps, inputMode: 'decimal' },
    onChange: (event) => {
      const typed = event.target.value.replace(CURRENCY_TEXT, '').trim();
      if (!NUMBER_TEXT.test(typed)) {
        return;
      }
      const number = typed.replace(/\s/g, '');
      const plain = toPlainNumber(number);
      const isInserted = (event.nativeEvent as InputEvent).inputType?.startsWith('insertFrom');
      setText(isInserted ? plain : number);
      onChange?.({ ...event, target: { ...event.target, value: plain } });
    },
    onBlur: (event) => {
      setText((text && toPlainNumber(text)) || null);
      onBlur?.(event);
    }
  };
}

/**
 * Outlined text-field atom with hairline borders and a green focus ring (from the theme).
 * Field size follows the active density — never hard-code `size="small"` at call sites.
 * With `type="number"` the field takes decimals (SDD-UI-001 §2.13), unless its `step` is 1.
 * Forwards its ref so it composes with react-hook-form's `register`.
 */
export const AppTextField = forwardRef<HTMLDivElement, TextFieldProps>(function AppTextField(
  props,
  ref
) {
  const isCompact = useLayoutStore((s) => s.isCompact);
  const decimalText = useDecimalText(props);
  const takesDecimals = props.type === 'number' && props.inputProps?.step !== 1;
  return (
    <TextField
      ref={ref}
      fullWidth
      variant="outlined"
      size={isCompact ? 'small' : 'medium'}
      {...props}
      {...(takesDecimals ? decimalText : {})}
    />
  );
});
