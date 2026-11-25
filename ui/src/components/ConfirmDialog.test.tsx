import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { tr } from '../strings/tr'
import { ConfirmDialog } from './ConfirmDialog'

function setup(confirmDisabled = false) {
  const onConfirm = vi.fn()
  const onCancel = vi.fn()
  render(
    <ConfirmDialog title="Silinsin mi?" confirmLabel="Sil" confirmDisabled={confirmDisabled} onConfirm={onConfirm} onCancel={onCancel}>
      <p>Bu işlem geri alınamaz.</p>
    </ConfirmDialog>,
  )
  return { onConfirm, onCancel, user: userEvent.setup() }
}

test('focus starts on cancel and the dialog is labelled by its title and body', () => {
  setup()
  const dialog = screen.getByRole('dialog', { name: 'Silinsin mi?' })
  expect(dialog).toHaveAttribute('aria-modal', 'true')
  expect(dialog).toHaveAccessibleDescription('Bu işlem geri alınamaz.')
  expect(screen.getByRole('button', { name: tr.confirm.cancel })).toHaveFocus()
})

test('Esc cancels, Enter on the initial focus cancels too', async () => {
  const { onConfirm, onCancel, user } = setup()
  await user.keyboard('{Escape}')
  expect(onCancel).toHaveBeenCalledTimes(1)
  await user.keyboard('{Enter}')
  expect(onCancel).toHaveBeenCalledTimes(2)
  expect(onConfirm).not.toHaveBeenCalled()
})

test('Tab is trapped inside the dialog', async () => {
  const { user } = setup()
  const cancel = screen.getByRole('button', { name: tr.confirm.cancel })
  const ok = screen.getByRole('button', { name: 'Sil' })
  await user.tab()
  expect(ok).toHaveFocus()
  await user.tab()
  expect(cancel).toHaveFocus()
  await user.tab({ shift: true })
  expect(ok).toHaveFocus()
})

test('a disabled confirm button cannot be reached or clicked', async () => {
  const { onConfirm, user } = setup(true)
  const ok = screen.getByRole('button', { name: 'Sil' })
  expect(ok).toBeDisabled()
  await user.tab()
  expect(screen.getByRole('button', { name: tr.confirm.cancel })).toHaveFocus()
  await user.click(ok)
  expect(onConfirm).not.toHaveBeenCalled()
})

test('focus on the dialog container itself still cycles inside', async () => {
  const { user } = setup()
  const dialog = screen.getByRole('dialog')
  expect(dialog).toHaveAttribute('tabindex', '-1')
  dialog.focus()
  await user.tab({ shift: true })
  expect(screen.getByRole('button', { name: 'Sil' })).toHaveFocus()
  dialog.focus()
  await user.tab()
  expect(screen.getByRole('button', { name: tr.confirm.cancel })).toHaveFocus()
})
