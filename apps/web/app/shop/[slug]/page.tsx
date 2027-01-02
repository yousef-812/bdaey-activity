import { notFound } from 'next/navigation';

import { AnnouncementStrip } from '@/components/AnnouncementStrip';
import { ProductAccordions, type AccordionItem } from '@/components/ProductAccordions';
import { ProductBuy } from '@/components/ProductBuy';
import { ProductFaq, type FaqItem } from '@/components/ProductFaq';
import { ProductGallery } from '@/components/ProductGallery';
import { DeliveryLine, ProductRow, StoreFooter, StoreHeader } from '@/components/StoreSections';
import { fetchStore } from '@/lib/api';
import { PageTree } from '@bdaey/store-ui';
import { loadPageTree } from '@/components/PageTreeData';
import type { StoreCategory, StoreHome, StoreProduct, StoreProductDetail } from '@/lib/storefront';

export const dynamic = 'force-dynamic';

/**
 * One product, rendered on the server for the host the visitor asked for.
 *
 * The frame is the home page's frame: the same announcement strip, the same header, the same
 * footer, from the same components. Below the buy area the page answers the questions a shop
 * answers on every product: what it is, how to care for it, what size to take, when it arrives,
 * and what other people bought.
 */
export default async function ProductPage({ params }: { params: Promise<{ slug: string }> }) {
  const { slug } = await params;
  const [product, home, categories] = await Promise.all([
    fetchStore<StoreProductDetail>(`/api/store/products/${encodeURIComponent(slug)}`),
    fetchStore<StoreHome>('/api/store/home'),
    fetchStore<StoreCategory[]>('/api/store/categories'),
  ]);

  if (!product) {
    notFound();
  }

  const productCategory = (categories ?? []).find((category) => category.id === product.categoryId) ?? null;

  const profile = home?.profile ?? null;
  const face = profile?.face ?? null;
  const announcement = face?.announcement;
  const delivery = face?.delivery?.estimate ?? null;
  const returnPolicy = profile?.returnPolicy ?? null;
  const payment = profile?.paymentInstructions ?? null;

  // Selling points: the product's own description, split where the shop wrote a line break or a
  // bullet. A description with one sentence stays one bullet rather than being padded.
  const points = (product.descriptionAr ?? '')
    .split(/\r?\n|•/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0);

  const accordions: AccordionItem[] = [];
  if (product.options.length > 0) {
    accordions.push({
      title: 'المقاسات',
      body: `المقاسات المتاحة: ${product.options
        .map((option) => `${option.name} ${option.values.join('، ')}`)
        .join(' · ')}.`,
    });
  }
  if (delivery) {
    accordions.push({ title: 'التوصيل', body: delivery });
  }

  const faq: FaqItem[] = [];
  if (delivery) {
    faq.push({ question: 'التوصيل بياخد قد إيه؟', answer: delivery });
  }
  if (returnPolicy) {
    faq.push({ question: 'أقدر أرجّع المنتج؟', answer: returnPolicy });
  }
  if (payment) {
    faq.push({ question: 'أدفع إزاي؟', answer: payment });
  }
  if (product.options.length > 0) {
    faq.push({
      question: 'أختار مقاس إيه؟',
      answer: `المقاسات المتاحة ${product.options[0].values.join('، ')}. لو بين مقاسين، خد الأكبر.`,
    });
  }

  // Two rows, each from a category the shop actually has: the product's own neighbours first,
  // then the next category along, falling back to the shop's other products when a category is
  // too thin to fill a row.
  const sameCategory = product.categoryId
    ? ((await fetchStore<{ items: StoreProduct[] }>(
        `/api/store/products?category=${product.categoryId}&limit=8`,
      ))?.items ?? [])
    : [];
  const related = sameCategory.filter((item) => item.id !== product.id).slice(0, 4);

  const neighbourCategory = (categories ?? []).find(
    (category) => category.id !== product.categoryId && !category.parentId,
  );
  const neighbourItems = neighbourCategory
    ? ((await fetchStore<{ items: StoreProduct[] }>(
        `/api/store/products?category=${neighbourCategory.id}&limit=8`,
      ))?.items ?? [])
    : [];
  const neighbours = neighbourItems.filter((item) => item.id !== product.id).slice(0, 8);

  const otherProducts = (home?.sections ?? [])
    .flatMap((section) => section.products)
    .filter((candidate, index, all) =>
      candidate.id !== product.id && all.findIndex((other) => other.id === candidate.id) === index);

  const wider = neighbours.length > 0 ? neighbours : otherProducts.slice(0, 8);
  const widerTitle = neighbours.length > 0 ? 'من أقسام تانية' : 'المزيد من المتجر';

  // The product page the builder saved. When it has nodes they are the page; when it is empty the
  // shop's own template below still draws one, so a shop that never opened the builder is unchanged.
  const built = await loadPageTree(categories ?? [], 'product', undefined, product.slug);
  if (built && built.roots.length > 0) {
    return (
      <>
        {announcement?.enabled && announcement.text ? <AnnouncementStrip text={announcement.text} /> : null}
        {profile ? <StoreHeader profile={profile} categories={categories ?? []} /> : null}
        {/* Not the template's `product` grid: that one is two columns built for its own gallery
            and info children, and a tree in it lands in a single 550px track. */}
        <main className="store-page">
          <PageTree roots={built.roots} products={built.products} categories={categories ?? []} />
        </main>
      </>
    );
  }

  return (
    <>
      {announcement?.enabled && announcement.text ? <AnnouncementStrip text={announcement.text} /> : null}
      {profile ? <StoreHeader profile={profile} categories={categories ?? []} /> : null}

      <main className="product">
        <nav className="product-crumbs" aria-label="مسار">
          <a href="/shop">المتجر</a>
          {productCategory ? (
            <>
              <span aria-hidden="true">/</span>
              <a href={`/shop?category=${productCategory.slug}`}>{productCategory.nameAr}</a>
            </>
          ) : null}
          <span aria-hidden="true">/</span>
          <span>{product.nameAr}</span>
        </nav>

        <ProductGallery images={product.images} name={product.nameAr} />

        <div className="product-info">
          <h1>
            {product.nameAr}
            {product.nameEn ? <span className="product-name-en">{product.nameEn}</span> : null}
          </h1>

          <ProductBuy product={product} />

          {profile ? <DeliveryLine profile={profile} /> : null}
        </div>

        {points.length > 0 ? (
          <section className="product-description">
            <h2>الوصف</h2>
            <ul>
              {points.map((point) => (
                <li key={point}>{point}</li>
              ))}
            </ul>
          </section>
        ) : null}

        <ProductAccordions items={accordions} />

        {related.length > 0 ? (
          <ProductRow section={{ kind: 'related', title: 'من نفس القسم', products: related }} />
        ) : null}

        {wider.length > 0 ? (
          <ProductRow section={{ kind: 'neighbours', title: widerTitle, products: wider }} />
        ) : null}

        <ProductFaq items={faq} />
      </main>

      {profile ? <StoreFooter profile={profile} /> : null}
    </>
  );
}
