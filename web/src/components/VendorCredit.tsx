import { useSession } from '../auth/Session';

/** The vendor's mark (its name when there is no logo). */
export function VendorCredit({ className = '' }: { className?: string }) {
  const { branding } = useSession();
  const vendor = branding?.vendor;
  return (
    <span className={`vendor-credit ${className}`}>
      {vendor?.logoUrl ? <img src={vendor.logoUrl} alt={vendor.fullName} className="vendor-logo" /> : <b>{vendor?.fullName}</b>}
    </span>
  );
}
