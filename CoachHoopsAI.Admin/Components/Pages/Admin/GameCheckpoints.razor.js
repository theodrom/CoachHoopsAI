// Live formatting for the checkpoint clock ([data-clock-input]): the coach types digits
// only and the colon is placed before the last two (745 -> 7:45, 1200 -> 12:00). One or
// two digits stay as typed, so 12 can still become 12:00; the page normalizes and checks
// the completed value when the field loses focus or the form is saved (30 -> 0:30).
// A digit is never refused because the value so far is invalid (8:01 can still become a
// four-digit time); only a fifth digit is. Pasted text such as "7:45" is read the same way.
// Listens on the document, because the form markup is re-created for each new entry.

const MAX_DIGITS = 4;
const isClockInput = el => el instanceof HTMLInputElement && el.matches("[data-clock-input]");
const digitsOf = text => text.replace(/\D/g, "");
const format = digits => digits.length <= 2 ? digits : `${digits.slice(0, -2)}:${digits.slice(-2)}`;

// The caret position just after the nth digit of a formatted value.
function caretAfterDigits(text, n) {
    if (n <= 0) return 0;
    let seen = 0;
    for (let i = 0; i < text.length; i++) {
        if (/\d/.test(text[i]) && ++seen === n) return i + 1;
    }
    return text.length;
}

let attached = false;

export function attachClockInputs() {
    if (attached) return;
    attached = true;

    // The value before each edit, to undo a fifth digit and to tell a deleted colon apart.
    document.addEventListener("beforeinput", e => {
        if (!isClockInput(e.target)) return;
        e.target.dataset.clockBefore = e.target.value;
        e.target.dataset.clockBeforeCaret = String(e.target.selectionStart ?? e.target.value.length);
    });

    document.addEventListener("input", e => {
        const input = e.target;
        if (!isClockInput(input)) return;

        const before = input.dataset.clockBefore ?? "";
        const raw = input.value;
        let digits = digitsOf(raw);
        let caretDigits = digitsOf(raw.slice(0, input.selectionStart ?? raw.length)).length;

        // Deleting only the colon would change nothing: delete the digit beside it instead.
        if (e.inputType?.startsWith("delete") && raw !== before && digits === digitsOf(before)) {
            if (e.inputType === "deleteContentBackward" && caretDigits > 0) {
                digits = digits.slice(0, caretDigits - 1) + digits.slice(caretDigits);
                caretDigits--;
            } else if (e.inputType === "deleteContentForward" && caretDigits < digits.length) {
                digits = digits.slice(0, caretDigits) + digits.slice(caretDigits + 1);
            }
        }

        if (digits.length > MAX_DIGITS) {
            // Too many digits (typed or pasted): keep the value as it was.
            input.value = before;
            const caret = Number(input.dataset.clockBeforeCaret ?? before.length);
            input.setSelectionRange(caret, caret);
            return;
        }

        const formatted = format(digits);
        if (formatted !== raw) {
            input.value = formatted;
            const caret = caretAfterDigits(formatted, caretDigits);
            input.setSelectionRange(caret, caret);
        }
    });
}
