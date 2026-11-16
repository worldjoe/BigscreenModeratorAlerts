(() => {
    const anchor = document.getElementById('poseVisibility-All');
    const group = anchor && anchor.parentElement && anchor.parentElement.parentElement &&
        anchor.parentElement.parentElement.parentElement;
    if (!group || !group.parentElement) return 'missing';

    const enabled = __MOD_ENABLED__;
    const current = __MOD_STATE__;
    const generation = '__MOD_GENERATION__';
    const busy = __MOD_BUSY__;
    const transferStatus = '__MOD_TRANSFER_STATUS__';
    const modes = ['first', 'always', 'off'];
    let control = document.getElementById('bigscreen-moderator-alerts');
    if (!control) {
        control = document.createElement('div');
        control.id = 'bigscreen-moderator-alerts';
        control.innerHTML = '<label class="block text-sm font-semibold">Moderator Alerts for all non-friends</label>' +
            '<div class="flex mt-1">' +
            '<button type="button" data-mode="first" class="text-sm text-white px-4 py-2 border border-gray-600 rounded-l-md">First 10 minutes</button>' +
            '<button type="button" data-mode="always" class="text-sm text-white px-4 py-2 border border-gray-600">Always</button>' +
            '<button type="button" data-mode="off" class="text-sm text-white px-4 py-2 border border-gray-600 rounded-r-md">Off</button>' +
            '</div><div data-description class="mt-1 text-sm text-green-400"></div>' +
            '<label class="block text-sm font-semibold mt-4">Blocked users</label>' +
            '<div class="flex mt-1">' +
            '<button type="button" data-transfer="export" class="bg-gray-700 text-sm text-white px-4 py-2 border border-gray-600 rounded-l-md">Export</button>' +
            '<button type="button" data-transfer="import" class="bg-gray-700 text-sm text-white px-4 py-2 border border-gray-600 rounded-r-md">Import</button>' +
            '</div><div data-transfer-status class="mt-1 text-sm text-green-400"></div>';
        control.querySelectorAll('button[data-mode]').forEach(button => {
            button.addEventListener('click', () => {
                if (button.disabled) return;
                control.dataset.pending = button.dataset.mode;
                render(button.dataset.mode, true);
            });
            control.querySelectorAll('button[data-transfer]').forEach(button => {
                button.addEventListener('click', () => {
                    if (button.disabled) return;
                    control.dataset.command = button.dataset.transfer;
                    renderTransfer(false, 'pending');
                });
            });
        });
        group.parentElement.insertBefore(control, group.nextSibling);
    }

    function render(value, available) {
        control.querySelectorAll('button[data-mode]').forEach(button => {
            const selected = button.dataset.mode === value;
            button.disabled = !available;
            button.setAttribute('aria-pressed', selected ? 'true' : 'false');
            button.classList.toggle('bg-blue-500', selected);
            button.classList.toggle('bg-gray-700', !selected);
            button.style.opacity = available ? '1' : '0.5';
        });
        const descriptions = {
            first: "Show alerts for 10 minutes after you or each non-friend joins the room, whichever is later.",
            always: 'Show alerts regardless of how long a non-friend has been in the room.',
            off: 'Do not show non-friend speaking alerts.'
        };
        control.querySelector('[data-description]').textContent = available
            ? descriptions[value]
            : 'Enable Moderator Alerts in Mod Selection first.';
    }

    function renderTransfer(available, state) {
        control.querySelectorAll('button[data-transfer]').forEach(button => {
            button.disabled = !available;
            button.style.opacity = available ? '1' : '0.5';
        });
        const messages = {
            idle: 'Export a backup or merge users from import.json.',
            pending: 'Starting transfer...',
            busy: 'Transfer in progress...',
            success: 'Transfer completed. See notification and README.',
            failure: 'Transfer failed. See MelonLoader log and README.'
        };
        control.querySelector('[data-transfer-status]').textContent = messages[state] || messages.idle;
    }

    if (control.dataset.generation !== generation) {
        control.dataset.pending = '';
        control.dataset.command = '';
        control.dataset.generation = generation;
    }
    const pending = control.dataset.pending;
    control.dataset.pending = '';
    const command = control.dataset.command;
    if (!pending) control.dataset.command = '';
    renderTransfer(enabled && !busy && !control.dataset.command, busy ? 'busy' : transferStatus);
    if (enabled && modes.includes(pending)) {
        render(pending, true);
        return pending;
    }
    render(current, enabled);
    if (enabled && !busy && (command === 'import' || command === 'export')) {
        renderTransfer(false, 'pending');
        return command;
    }
    return 'idle';
})()
