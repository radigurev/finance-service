import { describe, it, expect, vi, beforeEach } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import { renderWithProviders } from '@/test/renderWithProviders';
import { JournalEntryFormDialog } from './JournalEntryFormDialog';
import { updateJournalEntry } from '@/features/journal/api';
import { searchAccounts } from '@/features/accounts/api';
import { AccountType } from '@/features/accounts/types';
import {
  JournalEntryStatus,
  type JournalEntryDto,
  type JournalEntryLineDto
} from '@/features/journal/types';

vi.mock('@/features/journal/api');
vi.mock('@/features/accounts/api');
vi.mock('@/shared/hooks/useNomenclature', () => ({
  useNomenclature: () => ({
    countries: [],
    currencies: [
      { code: 'EUR', name: 'Euro' },
      { code: 'BGN', name: 'Bulgarian Lev' }
    ],
    isLoading: false,
    getStates: vi.fn(),
    getCities: vi.fn()
  })
}));

const updateJournalEntryMock = vi.mocked(updateJournalEntry);
const searchAccountsMock = vi.mocked(searchAccounts);

function line(over: Partial<JournalEntryLineDto>): JournalEntryLineDto {
  return {
    id: 1,
    accountId: 5,
    debitAmount: 0,
    creditAmount: 0,
    currencyCode: 'EUR',
    exchangeRate: 1,
    baseDebitAmount: 0,
    baseCreditAmount: 0,
    lineNumber: 1,
    description: null,
    ...over
  };
}

/** A balanced two-line draft, so only the amounts have to be typed. */
const draft: JournalEntryDto = {
  id: '11111111-1111-1111-1111-111111111111',
  entryNumber: null,
  entryDate: '2026-07-01T00:00:00+00:00',
  description: 'Bank fee',
  baseCurrencyCode: 'EUR',
  status: JournalEntryStatus.Draft,
  reversesEntryId: null,
  createdAt: '2026-07-01T00:00:00+00:00',
  postedAt: null,
  lines: [
    line({ id: 1, lineNumber: 1, debitAmount: 100, baseDebitAmount: 100 }),
    line({ id: 2, lineNumber: 2, creditAmount: 100, baseCreditAmount: 100 })
  ],
  rowVersion: 'AAAA'
};

describe('JournalEntryFormDialog (SDD-UI-001 §2.13)', () => {
  beforeEach(() => {
    updateJournalEntryMock.mockReset();
    searchAccountsMock.mockReset();
    searchAccountsMock.mockResolvedValue({
      items: [
        {
          id: 5,
          code: '1010',
          name: 'Cash on hand',
          type: AccountType.Asset,
          parentId: null,
          isActive: true,
          countryCode: 'BG',
          rowVersion: 'ACC1'
        }
      ],
      totalCount: 1,
      page: 1,
      pageSize: 200
    });
  });

  it('JournalForm_DecimalsTyped_SendsTheTypedAmounts', async () => {
    updateJournalEntryMock.mockResolvedValue(draft);
    const { user } = renderWithProviders(
      <JournalEntryFormDialog open entry={draft} onClose={vi.fn()} onSaved={vi.fn()} />
    );

    const dialog = await screen.findByRole('dialog');
    const debit = within(dialog).getAllByLabelText('Debit')[0];
    const credit = within(dialog).getAllByLabelText('Credit')[1];
    await user.clear(debit);
    await user.type(debit, '33,40');
    await user.clear(credit);
    await user.type(credit, '33,40');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(updateJournalEntryMock).toHaveBeenCalled());
    const { lines } = updateJournalEntryMock.mock.calls[0][1];
    expect(lines[0]).toMatchObject({ debitAmount: 33.4, baseDebitAmount: 33.4 });
    expect(lines[1]).toMatchObject({ creditAmount: 33.4, baseCreditAmount: 33.4 });
  });

  it('JournalForm_ConvertedLevDraft_StaysBalanced', async () => {
    const lev = { currencyCode: 'BGN', exchangeRate: 0.511292 };
    const levDraft: JournalEntryDto = {
      ...draft,
      lines: [
        line({ ...lev, id: 1, lineNumber: 1, debitAmount: 12, baseDebitAmount: 6.14 }),
        line({ ...lev, id: 2, lineNumber: 2, creditAmount: 10, baseCreditAmount: 5.12 }),
        line({ ...lev, id: 3, lineNumber: 3, creditAmount: 2, baseCreditAmount: 1.02 })
      ]
    };
    updateJournalEntryMock.mockResolvedValue(levDraft);
    const { user } = renderWithProviders(
      <JournalEntryFormDialog open entry={levDraft} onClose={vi.fn()} onSaved={vi.fn()} />
    );

    const save = within(await screen.findByRole('dialog')).getByRole('button', { name: 'Save' });
    expect(save).toBeEnabled();
    expect(screen.queryByText('-0.00')).not.toBeInTheDocument();
    await user.click(save);

    await waitFor(() => expect(updateJournalEntryMock).toHaveBeenCalled());
    const { lines } = updateJournalEntryMock.mock.calls[0][1];
    expect(lines[0]).toMatchObject({ exchangeRate: 0.511292, baseDebitAmount: 6.14 });
    expect(lines[1].baseCreditAmount).toBe(5.12);
    expect(lines[2].baseCreditAmount).toBe(1.02);
  });
});
