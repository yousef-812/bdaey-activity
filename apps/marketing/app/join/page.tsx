import JoinForm from '@/components/JoinForm';

export const metadata = {
  title: 'قولنا عن محلك — bdaey',
};

export default function Join() {
  return (
    <main>
      <h1>قولنا عن محلك</h1>
      <p className="muted">
        سيب اسم المحل واسمك ورقم موبايلك، وهنكلمك. لو معاك كود خصم اكتبه، وهنقولك بياخد كام.
      </p>
      <JoinForm />
    </main>
  );
}
