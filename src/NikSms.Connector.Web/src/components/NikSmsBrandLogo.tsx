import niksmsLogoLight from '../assets/niksms-logo.svg';
import niksmsLogoDark from '../assets/niksms-logo-white.svg';

interface NikSmsBrandLogoProps {
  className?: string;
  alt?: string;
}

export function NikSmsBrandLogo({ className = 'h-8 w-auto', alt = 'NikSms' }: NikSmsBrandLogoProps) {
  return (
    <>
      <img src={niksmsLogoLight} alt={alt} className={`dark:hidden ${className}`} />
      <img src={niksmsLogoDark} alt={alt} className={`hidden dark:block ${className}`} />
    </>
  );
}
