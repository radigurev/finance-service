import { useState } from 'react';
import { describe, it, expect } from 'vitest';
import { fireEvent, screen } from '@testing-library/react';
import { renderWithProviders } from '@/test/renderWithProviders';
import { AppTextField } from './AppTextField';

/** Binds the field the way the forms do: the text becomes a number after every change. */
function AmountForm() {
  const [amount, setAmount] = useState(0);
  return (
    <>
      <AppTextField
        type="number"
        value={amount}
        onChange={(e) => setAmount(Number(e.target.value))}
        inputProps={{ min: 0, step: '0.01', 'aria-label': 'Amount' }}
      />
      <output>{amount}</output>
      <button type="button" onClick={() => setAmount(50)}>
        Apply max
      </button>
    </>
  );
}

describe('AppTextField number fields (SDD-UI-001 §2.13)', () => {
  it('NumberField_UnfinishedDecimal_KeepsTheTypedText', () => {
    renderWithProviders(<AmountForm />);
    const field = screen.getByLabelText('Amount');

    fireEvent.input(field, { target: { value: '33' } });
    fireEvent.input(field, { target: { value: '33.' } });
    expect(field).toHaveDisplayValue('33.');

    fireEvent.input(field, { target: { value: '33.4' } });
    fireEvent.input(field, { target: { value: '33.40' } });
    expect(field).toHaveDisplayValue('33.40');
    expect(screen.getByRole('status').textContent).toBe('33.4');
  });

  it.each([
    ['33.40', '33.4', '33.40'],
    ['33,40', '33.4', '33.40'],
    ['33..40', '33.4', '33.40'],
    ['1,234.56', '1234.56', '1234.56'],
    ['1 234,56', '1234.56', '1234.56'],
    ['1,234,50', '1234.5', '1234.50'],
    ['1.234.50', '1234.5', '1234.50'],
    ['1,234,567', '1234567', '1234567'],
    ['1,234.', '1234', '1234'],
    ['1,234,', '1234', '1234']
  ])('NumberField_TypedText_GivesTheNumber: %s', async (typed, number, shown) => {
    const { user } = renderWithProviders(<AmountForm />);
    const field = screen.getByLabelText('Amount');

    await user.type(field, typed);
    await user.tab();

    expect(screen.getByRole('status').textContent).toBe(number);
    expect(field).toHaveDisplayValue(shown);
  });

  it.each([
    ['1,234.56', '1234.56'],
    ['1.234,56', '1234.56'],
    ['1\u00a0234,56 лв.', '1234.56'],
    ['1,234,50', '1234.50'],
    ['1.234.50', '1234.50'],
    ['1,234,567', '1234567'],
    ['1.234.567', '1234567'],
    ['1,234', '1.234']
  ])('NumberField_PastedText_ShowsThePlainNumber: %s', async (pasted, shown) => {
    const { user } = renderWithProviders(<AmountForm />);
    const field = screen.getByLabelText('Amount');

    await user.click(field);
    await user.paste(pasted);

    expect(field).toHaveDisplayValue(shown);
  });

  it.each(['12.05.2026', '10,05\t20,10', '1.23E+05', '(1,234.56)'])(
    'NumberField_TextThatIsNotOneNumber_IsIgnored: %s',
    async (pasted) => {
      const { user } = renderWithProviders(<AmountForm />);
      const field = screen.getByLabelText('Amount');

      await user.click(field);
      await user.paste(pasted);

      expect(field).toHaveDisplayValue('0');
      expect(screen.getByRole('status').textContent).toBe('0');
    }
  );

  it('NumberField_Emptied_ShowsZeroAfterLeaving', async () => {
    const { user } = renderWithProviders(<AmountForm />);
    const field = screen.getByLabelText('Amount');

    await user.clear(field);
    expect(field).toHaveDisplayValue('');

    await user.tab();
    expect(field).toHaveDisplayValue('0');
  });

  it('NumberField_NumberSetByTheForm_ReplacesTheTypedText', async () => {
    const { user } = renderWithProviders(<AmountForm />);
    const field = screen.getByLabelText('Amount');

    await user.type(field, '33.40');
    await user.click(screen.getByRole('button', { name: 'Apply max' }));

    expect(field).toHaveDisplayValue('50');
  });

  it('NumberField_WholeNumberStep_StaysABrowserNumberField', () => {
    renderWithProviders(
      <AppTextField type="number" inputProps={{ step: 1, 'aria-label': 'Fiscal year' }} />
    );

    expect(screen.getByLabelText('Fiscal year')).toHaveAttribute('type', 'number');
  });
});
