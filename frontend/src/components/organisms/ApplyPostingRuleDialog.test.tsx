import { describe, it, expect, vi } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import { renderWithProviders } from '@/test/renderWithProviders';
import { ApplyPostingRuleDialog } from './ApplyPostingRuleDialog';
import { applyPostingRule } from '@/features/postingRules/api';
import { JournalEntryStatus } from '@/features/journal/types';
import type { PostingRuleDto } from '@/features/postingRules/types';

vi.mock('@/features/postingRules/api');
vi.mock('@/shared/hooks/useNomenclature', () => ({
  useNomenclature: () => ({
    countries: [],
    currencies: [
      { code: 'EUR', name: 'Euro' },
      { code: 'BGN', name: 'Bulgarian Lev' },
      { code: 'USD', name: 'US Dollar' }
    ],
    isLoading: false,
    getStates: vi.fn(),
    getCities: vi.fn()
  })
}));

const applyPostingRuleMock = vi.mocked(applyPostingRule);

const rule: PostingRuleDto = {
  id: 1,
  ruleKey: 'SALE_INVOICE',
  description: 'Sale invoice',
  countryCode: 'BG',
  isActive: true,
  lines: [],
  rowVersion: 'AAAA'
};

describe('ApplyPostingRuleDialog (SDD-FIN-006 §2.5)', () => {
  it('ApplyDialog_OpensInEuro_AndSendsATypedDollarRate', async () => {
    applyPostingRuleMock.mockResolvedValue({
      id: 'je-1',
      entryNumber: 'JE-2026-000001',
      entryDate: '2026-07-01T00:00:00+00:00',
      description: 'Sale invoice',
      baseCurrencyCode: 'EUR',
      status: JournalEntryStatus.Posted,
      reversesEntryId: null,
      createdAt: '2026-07-01T00:00:00+00:00',
      postedAt: '2026-07-01T00:00:00+00:00',
      lines: [],
      rowVersion: 'AAAA'
    });
    const { user } = renderWithProviders(<ApplyPostingRuleDialog rule={rule} onClose={vi.fn()} />);

    const dialog = await screen.findByRole('dialog');
    const currency = within(dialog).getByRole('combobox');
    const rate = within(dialog).getByLabelText(/^Rate/);
    expect(currency).toHaveTextContent('EUR');
    expect(rate).toHaveValue('1');
    expect(rate).toBeDisabled();

    await user.click(currency);
    await user.click(await screen.findByRole('option', { name: 'USD' }));
    expect(within(dialog).getByText('Rate: how many EUR for 1 USD.')).toBeInTheDocument();
    await user.clear(rate);
    await user.type(rate, '0.923456');
    await user.click(within(dialog).getByRole('button', { name: 'Apply' }));

    await waitFor(() => expect(applyPostingRuleMock).toHaveBeenCalled());
    expect(applyPostingRuleMock.mock.calls[0][0]).toMatchObject({
      currencyCode: 'USD',
      exchangeRate: 0.923456
    });
  });
});
