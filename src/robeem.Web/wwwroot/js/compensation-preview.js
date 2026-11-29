// The compensation report's preview: while the choices on the form change, the totals show what Approve would give.
// Nothing is saved or applied here; the page only does the arithmetic the server does when the choices are approved:
//   overtime added      = the overtime lines chosen as Overtime
//   covered by leave    = for a line chosen as paid, sick or unpaid leave, the minutes a leave can be placed on (never more than the line)
//   under time remaining = what the leave leaves of a line, and none of a line chosen as Ignore
//   balance             = overtime added - under time remaining
(function () {
    'use strict';

    var form = document.getElementById('decide-form');
    var summary = document.getElementById('compensation-summary');
    if (!form || !summary) {
        return;
    }

    var choices = Array.prototype.slice.call(form.querySelectorAll('select.decision-choice'));
    if (choices.length === 0) {
        return;
    }

    var badge = document.getElementById('preview-badge');

    function whole(value) {
        var n = parseInt(value, 10);
        return isNaN(n) ? 0 : n;
    }

    function hours(minutes) {
        var total = Math.abs(minutes);
        var mm = total % 60;
        return Math.floor(total / 60) + ':' + (mm < 10 ? '0' : '') + mm;
    }

    function signed(minutes) {
        return minutes > 0 ? '+' + hours(minutes) : minutes < 0 ? '−' + hours(minutes) : hours(0);
    }

    function show(name, text) {
        var cells = summary.querySelectorAll('[data-live="' + name + '"]');
        for (var i = 0; i < cells.length; i++) {
            cells[i].textContent = text;
        }
    }

    function recalculate() {
        var counted = 0;
        var overtimeIgnored = 0;
        var undertimeIgnored = 0;
        var remaining = 0;
        var paid = whole(summary.getAttribute('data-leave-paid'));
        var sick = whole(summary.getAttribute('data-leave-sick'));
        var unpaid = whole(summary.getAttribute('data-leave-unpaid'));
        var changed = false;

        choices.forEach(function (select) {
            var row = select.closest('tr');
            var minutes = whole(row.getAttribute('data-minutes'));
            var placeable = whole(row.getAttribute('data-placeable'));
            var choice = select.value;
            changed = changed || choice !== select.getAttribute('data-start');

            if (row.getAttribute('data-line-kind') === 'Overtime') {
                if (choice === 'Overtime') {
                    counted += minutes;
                } else {
                    overtimeIgnored += minutes;
                }

                return;
            }

            if (choice === 'Ignore') {
                undertimeIgnored += minutes;
                return;
            }

            var covered = Math.min(minutes, placeable);
            remaining += minutes - covered;
            if (choice === 'PaidLeave') {
                paid += covered;
            } else if (choice === 'SickLeave') {
                sick += covered;
            } else if (choice === 'UnpaidLeave') {
                unpaid += covered;
            }
        });

        show('leave-paid', hours(paid));
        show('leave-sick', hours(sick));
        show('leave-unpaid', hours(unpaid));
        show('overtime-ignored', hours(overtimeIgnored));
        show('undertime-ignored', hours(undertimeIgnored));
        show('overtime-counted', hours(counted));
        show('undertime-remaining', hours(remaining));
        show('balance', signed(counted - remaining));
        if (badge) {
            badge.classList.remove('d-none');
        }
    }

    form.addEventListener('change', function (event) {
        if (event.target && event.target.classList && event.target.classList.contains('decision-choice')) {
            recalculate();
        }
    });

    var reset = document.getElementById('reset-decisions');
    if (reset) {
        reset.addEventListener('click', function () {
            choices.forEach(function (select) {
                select.value = select.getAttribute('data-start');
            });
            recalculate();
        });
    }

    recalculate();
})();
