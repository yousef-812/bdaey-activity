import JoinForm from '@/components/JoinForm';

export const metadata = {
  title: 'قولنا عن محلك — bdaey',
};

export default function Join() {
  return (
    <main className="mx-auto max-w-[40rem] px-5 pt-12 pb-20">
      <h1 className="mb-2 text-[clamp(1.7rem,4vw,2.3rem)]">قولنا عن محلك</h1>
      <p className="text-muted">
        سيب اسم المحل واسمك ورقم موبايلك، وهنكلمك. لو معاك كود خصم اكتبه، وهنقولك بياخد كام.
      </p>
      <JoinForm />
    </main>
  );
}
