import { PageTransition } from '@/components/common';
import {
  HeroSection,
  WhyUsSection,
  DestinationsGrid,
  ReviewsSlider,
} from '@/components/home';

export default function HomePage() {
  return (
    <PageTransition>
      <HeroSection />
      <WhyUsSection />
      <DestinationsGrid />
      <ReviewsSlider />
    </PageTransition>
  );
}
