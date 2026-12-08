import { usePage } from './page';

/** A screen of the approved portal that is scheduled for a later build phase on this branch. */
export function Pending({ title, phase }: { title: string; phase: number }) {
  usePage({ title, sub: 'Department: Vislon (VS) Assembly' }, [title]);
  return (
    <div className="panel">
      <div className="empty">This screen is built in phase {phase} of the Check Sheets module.<br />Data entry and approvals are ready to use now.</div>
    </div>
  );
}
