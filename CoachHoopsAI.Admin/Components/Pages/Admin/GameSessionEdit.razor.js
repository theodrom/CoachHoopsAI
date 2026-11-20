// Today's date in the browser's (coach's) local time zone, as yyyy-MM-dd.
// Blazor Server code runs on the server, whose "today" can differ from the coach's.
export function getLocalDateIso() {
    const now = new Date();
    const month = String(now.getMonth() + 1).padStart(2, "0");
    const day = String(now.getDate()).padStart(2, "0");
    return `${now.getFullYear()}-${month}-${day}`;
}
